using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;

namespace AutomationPlatform.Platform.Windows.Elevation;

/// <summary>Controle de serviços do Windows. Uma porta pequena e nomeada, para o executor poder ser testado com uma versão falsa.</summary>
public interface IServiceControl
{
    /// <summary>Estado atual do serviço; null = o Windows não o encontrou.</summary>
    Task<ServiceState?> GetStateAsync(string serviceName, CancellationToken cancellationToken);

    /// <summary>Para (se estiver rodando) e inicia o serviço, esperando cada passo terminar.</summary>
    Task<ControlResult> RestartAsync(string serviceName, CancellationToken cancellationToken);
}

/// <summary>Diz se o processo atual está elevado (rodando com poder de administrador).</summary>
public interface IElevationProbe
{
    bool IsElevated { get; }
}

/// <summary>
/// O que roda DENTRO do processo elevado. Aceita só ações da lista fixa de <see cref="ElevatedProtocol"/>, com
/// parâmetros validados; não interpreta comando livre. Não confia no chamador: confere sozinho que está elevado e
/// revalida a condição de agir antes de mexer em qualquer coisa. Devolve um código de saída (ver o protocolo).
/// </summary>
/// <param name="drivers">Peças para instalar drivers; null = as ações de instalar driver são recusadas (sem manipulador).</param>
/// <param name="printers">Peças para renomear uma fila; null = renomear é recusado (sem manipulador).</param>
public sealed class ElevatedActionRunner(
    IServiceControl services, IElevationProbe probe, DriverInstallParts? drivers = null, PrinterAdminParts? printers = null)
{
    /// <summary>O único serviço que esta ação mexe. Fixo no código, nunca vem do pedido.</summary>
    public const string SpoolerServiceName = "Spooler";

    public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken) =>
        (await RunWithReportAsync(args, cancellationToken)).ExitCode;

    /// <summary>O mesmo que <see cref="RunAsync"/>, mais a evidência do que foi visto ao agir (null = a ação não produz).</summary>
    public async Task<(int ExitCode, ElevatedReport? Report)> RunWithReportAsync(string[] args, CancellationToken cancellationToken)
    {
        // 1. Pedido bem formado e da lista fixa; senão, recusa sem tocar em nada.
        if (ElevatedProtocol.Parse(args) is not { } request) return (ElevatedProtocol.Refused, null);
        if (!ElevatedProtocol.AllowedActions.Contains(request.ActionId, StringComparer.Ordinal)) return (ElevatedProtocol.Refused, null);

        // 1b. Parâmetro que a ação não aceita: recusa já aqui, para todo pedido inválido ter o mesmo código, elevado ou não.
        if (request.Printer is not null && !ElevatedProtocol.ActionsWithPrinter.Contains(request.ActionId, StringComparer.Ordinal))
            return (ElevatedProtocol.Refused, null);
        if (request.NewName is not null && request.ActionId != PrinterActionIds.RenamePrinter) return (ElevatedProtocol.Refused, null);

        // 2. Sem elevação de verdade não há o que fazer (ex.: alguém abriu o executor sem passar pela aprovação).
        if (!probe.IsElevated) return (ElevatedProtocol.NotElevated, null);

        return request.ActionId switch
        {
            PrinterActionIds.RestartSpooler => (await RestartSpoolerAsync(request, cancellationToken), null),
            PrinterActionIds.InstallArgoxDriver => await InstallDriverAsync(request, cancellationToken),
            PrinterActionIds.RenamePrinter => (await RenamePrinterAsync(request, cancellationToken), null),
            _ => (ElevatedProtocol.Refused, null)   // na lista mas sem manipulador: recusa, nunca "tenta algo parecido"
        };
    }

    /// <summary>
    /// Renomeia uma fila. Não confia no pedido: relê as filas aqui dentro, confere que a fila existe e aplica de novo as regras do
    /// nome (vazio, caracteres proibidos, repetido). Só renomeia; nada é apagado.
    /// </summary>
    private async Task<int> RenamePrinterAsync(ElevatedRequest request, CancellationToken ct)
    {
        if (printers is null || request.Printer is not { } printer || request.NewName is not { } newName) return ElevatedProtocol.Refused;

        var queues = await printers.System.GetPrinterStatesAsync(ct);
        if (!queues.IsConsulted) return ElevatedProtocol.PreconditionNotMet;
        var names = queues.Items.Select(q => q.Name).ToList();
        if (!names.Contains(printer, StringComparer.OrdinalIgnoreCase)) return ElevatedProtocol.PreconditionNotMet;
        if (PrinterNameRules.Problem(newName, printer, names) is not null) return ElevatedProtocol.Refused;

        var result = await printers.Settings.RenameAsync(printer, newName.Trim(), ct);
        return result.Succeeded ? ElevatedProtocol.Done : ElevatedProtocol.Failed;
    }

    /// <summary>
    /// Instala o pacote de driver da ação. Tudo o que define O QUE instalar vem do catálogo embutido e da pasta ao lado do
    /// executor, nunca do pedido: o pedido só diz qual ação da lista fixa. Antes do pnputil, nesta ordem: o pacote existe,
    /// a pasta e os arquivos não podem ser trocados por usuário comum (senão a conferência da assinatura valeria para um
    /// arquivo e o pnputil leria outro) e o .cat tem assinatura válida do signatário esperado.
    /// <para>Depois do pnputil, só LÊ e anota: o código e a saída dele, se o driver ficou no spooler e, com 3010, o motivo
    /// que o Windows escreveu no log. 0 e 3010 seguem o mesmo caminho; quem diz se deu certo é a conferência da janela.</para>
    /// </summary>
    private async Task<(int, ElevatedReport?)> InstallDriverAsync(ElevatedRequest request, CancellationToken ct)
    {
        if (request.Printer is not null) return (ElevatedProtocol.Refused, null);   // esta ação não recebe parâmetro
        if (drivers is null) return (ElevatedProtocol.Refused, null);
        if (drivers.Catalog.FindByAction(request.ActionId)?.Package is not { } package) return (ElevatedProtocol.Refused, null);

        // Sem o pacote na pasta ao lado, o de dentro do exe (só o desta ação), numa pasta nova e protegida, apagada no fim.
        // Dali em diante vale tudo igual: pasta protegida, assinatura, pnputil.
        ExtractedPackage? extracted = null;
        if (!File.Exists(Path.Combine(drivers.Root, package.RelativeInfPath)) && drivers.Embedded is { } embedded)
        {
            try { extracted = embedded.Extract(package); }
            catch (InvalidDataException) { return (ElevatedProtocol.PackageNotTrusted, null); }
            catch (IOException) { return (ElevatedProtocol.Failed, null); }
            catch (UnauthorizedAccessException) { return (ElevatedProtocol.Failed, null); }
        }
        using var cleanup = extracted;

        var root = Path.GetFullPath(extracted?.Root ?? drivers.Root);
        var inf = Path.GetFullPath(Path.Combine(root, package.RelativeInfPath));
        var catalog = Path.GetFullPath(Path.Combine(root, package.RelativeCatalogPath));
        // O catálogo já só aceita nomes simples; esta é a segunda trava: nada fora da pasta drivers\.
        var inside = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!inf.StartsWith(inside, StringComparison.OrdinalIgnoreCase) || !catalog.StartsWith(inside, StringComparison.OrdinalIgnoreCase))
            return (ElevatedProtocol.Refused, null);

        if (!File.Exists(inf) || !File.Exists(catalog)) return (ElevatedProtocol.PackageMissing, null);

        if (!ExecutableTrust.Check(inf, drivers.Acl).Trusted || !ExecutableTrust.Check(catalog, drivers.Acl).Trusted)
            return (ElevatedProtocol.PackageNotTrusted, null);

        // O andamento vai ao vivo para a tela de progresso (só leitura; quem decide o resultado é a conferência).
        ElevatedActivity.Report(ActivityStage.Package, extracted is null
            ? $"Pacote do driver em {root}" : $"Pacote do driver tirado de dentro do Automaxion para {root}");
        ElevatedActivity.Report(ActivityStage.Signature, $"Conferindo a assinatura de {package.Catalog}…");
        var signature = drivers.Installer.VerifySignature(catalog);
        if (!signature.Valid || !string.Equals(signature.Signer, package.Signer, StringComparison.Ordinal))
        {
            ElevatedActivity.Report(ActivityStage.Signature, $"A assinatura não confere ({signature.Detail}). Nada foi instalado.");
            return (ElevatedProtocol.PackageNotTrusted, null);
        }
        ElevatedActivity.Report(ActivityStage.Signature, $"Assinatura válida: {signature.Signer}");

        var started = DateTime.Now;   // o log do Windows grava a hora local
        ElevatedActivity.Report(ActivityStage.Install, $"pnputil /add-driver {package.Inf} /install");
        var run = await drivers.Installer.AddAndInstallAsync(inf, ct);
        ElevatedActivity.Report(ActivityStage.Install, run.ExitCode is { } code ? $"pnputil terminou com o código {code}" : run.Failure ?? "o pnputil não terminou");
        var report = new ElevatedReport
        {
            PnpUtilExitCode = run.ExitCode, PnpUtilOutput = Cap(run.Output), PnpUtilFailure = run.Failure, QueueDriver = package.QueueDriver
        };
        if (!run.Installed) return (ElevatedProtocol.Failed, report);

        if (drivers.Spooler is { } spooler)
            report = report with { DriverInSpooler = DriverRegistration.IsRegistered(await spooler.GetPrinterDriversAsync(ct), package.QueueDriver) };

        if (run.ExitCode == PnpUtilRun.RebootRequired)
        {
            var lines = drivers.SetupLog?.Read() is { } log ? SetupLogSection.RebootLines(log, inf, started) : [];
            report = report with { RebootCause = RebootReasons.Classify(lines).Text, SetupLogLines = lines };
        }

        // Na MESMA aprovação: espera a fila do Windows e só cria se a conferência disser "não encontrada".
        if (drivers is { Spooler: { } system, Devices: { } devices, Queues: { } queues }
            && drivers.Catalog.FindByAction(request.ActionId) is { } model)
        {
            ElevatedActivity.Report(ActivityStage.Queue, "Esperando a impressora aparecer no Windows…");
            var provision = await new QueueProvisioner(system, devices, queues, drivers.Delay).ProvisionAsync(model, ct);
            ElevatedActivity.Report(ActivityStage.Queue, provision.Detail);
            report = report with { QueueOutcome = provision.Outcome.ToString(), QueueDetail = provision.Detail };
        }
        ElevatedActivity.Report(ActivityStage.Done, "Instalação terminada. Agora a conferência relê o Windows.");
        return (ElevatedProtocol.Done, report);
    }

    private static string Cap(string text) =>
        text.Length <= ElevatedReport.MaxTextLength ? text : text[..(ElevatedReport.MaxTextLength - 1)] + "…";

    private async Task<int> RestartSpoolerAsync(ElevatedRequest request, CancellationToken ct)
    {
        if (request.Printer is not null) return ElevatedProtocol.Refused;   // esta ação não recebe parâmetro

        // Revalida por conta própria: o serviço existe?
        if (await services.GetStateAsync(SpoolerServiceName, ct) is null) return ElevatedProtocol.PreconditionNotMet;

        var result = await services.RestartAsync(SpoolerServiceName, ct);
        return result.Succeeded ? ElevatedProtocol.Done : ElevatedProtocol.Failed;
    }
}

/// <summary>O que o executor usa para renomear uma fila: a leitura das filas (para revalidar) e a ordem de renomear.</summary>
public sealed record PrinterAdminParts(IPrintSystemProvider System, IPrinterSettings Settings)
{
    public static PrinterAdminParts CreateDefault() => new(new WmiPrintSystemProvider(), new WmiPrinterControl());
}
