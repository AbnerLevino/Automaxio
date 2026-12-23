using AutomationPlatform.Diagnostics.Printing;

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
public sealed class ElevatedActionRunner(IServiceControl services, IElevationProbe probe, DriverInstallParts? drivers = null)
{
    /// <summary>O único serviço que esta ação mexe. Fixo no código, nunca vem do pedido.</summary>
    public const string SpoolerServiceName = "Spooler";

    public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        // 1. Pedido bem formado e da lista fixa; senão, recusa sem tocar em nada.
        if (ElevatedProtocol.Parse(args) is not { } request) return ElevatedProtocol.Refused;
        if (!ElevatedProtocol.AllowedActions.Contains(request.ActionId, StringComparer.Ordinal)) return ElevatedProtocol.Refused;

        // 1b. Parâmetro que a ação não aceita: recusa já aqui, para todo pedido inválido ter o mesmo código, elevado ou não.
        if (request.Printer is not null && !ElevatedProtocol.ActionsWithPrinter.Contains(request.ActionId, StringComparer.Ordinal))
            return ElevatedProtocol.Refused;

        // 2. Sem elevação de verdade não há o que fazer (ex.: alguém abriu o executor sem passar pela aprovação).
        if (!probe.IsElevated) return ElevatedProtocol.NotElevated;

        return request.ActionId switch
        {
            PrinterActionIds.RestartSpooler => await RestartSpoolerAsync(request, cancellationToken),
            PrinterActionIds.InstallArgoxDriver => await InstallDriverAsync(request, cancellationToken),
            _ => ElevatedProtocol.Refused   // na lista mas sem manipulador: recusa, nunca "tenta algo parecido"
        };
    }

    /// <summary>
    /// Instala o pacote de driver da ação. Tudo o que define O QUE instalar vem do catálogo embutido e da pasta ao lado do
    /// executor, nunca do pedido: o pedido só diz qual ação da lista fixa. Antes do pnputil, nesta ordem: o pacote existe,
    /// a pasta e os arquivos não podem ser trocados por usuário comum (senão a conferência da assinatura valeria para um
    /// arquivo e o pnputil leria outro) e o .cat tem assinatura válida do signatário esperado.
    /// </summary>
    private async Task<int> InstallDriverAsync(ElevatedRequest request, CancellationToken ct)
    {
        if (request.Printer is not null) return ElevatedProtocol.Refused;   // esta ação não recebe parâmetro
        if (drivers is null) return ElevatedProtocol.Refused;
        if (drivers.Catalog.FindByAction(request.ActionId)?.Package is not { } package) return ElevatedProtocol.Refused;

        var root = Path.GetFullPath(drivers.Root);
        var inf = Path.GetFullPath(Path.Combine(root, package.RelativeInfPath));
        var catalog = Path.GetFullPath(Path.Combine(root, package.RelativeCatalogPath));
        // O catálogo já só aceita nomes simples; esta é a segunda trava: nada fora da pasta drivers\.
        var inside = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!inf.StartsWith(inside, StringComparison.OrdinalIgnoreCase) || !catalog.StartsWith(inside, StringComparison.OrdinalIgnoreCase))
            return ElevatedProtocol.Refused;

        if (!File.Exists(inf) || !File.Exists(catalog)) return ElevatedProtocol.PackageMissing;

        if (!ExecutableTrust.Check(inf, drivers.Acl).Trusted || !ExecutableTrust.Check(catalog, drivers.Acl).Trusted)
            return ElevatedProtocol.PackageNotTrusted;

        var signature = drivers.Installer.VerifySignature(catalog);
        if (!signature.Valid || !string.Equals(signature.Signer, package.Signer, StringComparison.Ordinal))
            return ElevatedProtocol.PackageNotTrusted;

        var result = await drivers.Installer.AddAndInstallAsync(inf, ct);
        return result.Succeeded ? ElevatedProtocol.Done : ElevatedProtocol.Failed;
    }

    private async Task<int> RestartSpoolerAsync(ElevatedRequest request, CancellationToken ct)
    {
        if (request.Printer is not null) return ElevatedProtocol.Refused;   // esta ação não recebe parâmetro

        // Revalida por conta própria: o serviço existe?
        if (await services.GetStateAsync(SpoolerServiceName, ct) is null) return ElevatedProtocol.PreconditionNotMet;

        var result = await services.RestartAsync(SpoolerServiceName, ct);
        return result.Succeeded ? ElevatedProtocol.Done : ElevatedProtocol.Failed;
    }
}
