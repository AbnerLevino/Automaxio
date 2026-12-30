using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Platform.Windows.Elevation;

namespace AutomationPlatform.Platform.Windows;

/// <summary>
/// Dados FALSOS de impressão, só para ver a janela reagir a cada problema sem mexer no Windows.
/// Nada aqui lê ou altera o computador: até as "correções" só mudam estes dados falsos. Quem usa tem de deixar claro na tela que é demonstração.
/// </summary>
public sealed class DemoPrintingProvider
    : IPrintSystemProvider, IPrintDeviceProvider, IPrinterConnectionProvider, IPrinterControl, IPrinterSettings, IElevatedExecutor
{
    private const string Usb = "HP LaserJet (demo)";
    private const string Pdf = "Microsoft Print to PDF";
    private const string Net = "Epson de Rede (demo)";

    // Drivers falsos: um que o catálogo de homologadas não conhece (HP) e um que conhece (Epson TM-T20X).
    private const string UsbDriver = "HP Universal Printing PCL 6";
    private const string PdfDriver = "Microsoft Print To PDF";
    private const string NetDriver = "EPSON TM-T20X Receipt";

    private static readonly IReadOnlyList<PrinterDriverInfo> Drivers =
    [
        new(UsbDriver, "HP", "61.270.1.25555", "Windows x64"),
        new(PdfDriver, "Microsoft", "10.0.26100.1", "Windows x64"),
        new(NetDriver, "EPSON", "6.0.2.0", "Windows x64")
    ];

    public Task<SourceResult<PrinterDriverInfo>> GetPrinterDriversAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Answer(Drivers));

    /// <summary>Nomes aceitos por <see cref="Create"/>, com uma descrição curta de cada um.</summary>
    public static IReadOnlyDictionary<string, string> Scenarios { get; } = new Dictionary<string, string>
    {
        ["tudo-ok"] = "Tudo funcionando",
        ["spooler-parado"] = "Serviço de impressão (Spooler) parado",
        ["pausada"] = "Fila da impressora pausada",
        ["offline"] = "Impressora offline",
        ["sem-porta"] = "Fila física sem porta",
        ["erro-dispositivo"] = "Windows reporta erro no dispositivo (código 28)",
        ["papel-atolado"] = "Impressora reporta papel atolado",
        ["pouco-toner"] = "Só um aviso de pouco toner",
        ["fila-presa"] = "Trabalho preso na fila",
        ["padrao-virtual"] = "Padrão é o PDF, com impressora física instalada",
        ["sem-impressora"] = "Nenhuma impressora física",
        ["sem-acesso"] = "Windows nega a leitura (resultado inconclusivo)",
        ["varias"] = "Várias causas ao mesmo tempo",
        ["usb-identificada"] = "USB: modelo identificado pelo ID que a própria impressora envia",
        ["usb-nao-identificada"] = "USB: não consegui identificar o modelo (sem ID, VID/PID fora da tabela, driver genérico)",
        ["usb-fila-diferente"] = "USB: a fila usa o driver de outro modelo",
        ["usb-sem-driver"] = "USB: impressora conectada sem driver (código 28)",
        ["usb-serial"] = "Impressora em porta COM (conversor USB-serial): não identificada",
        ["usb-sem-fila-argox"] = "USB: Argox OS-214 plus conectada sem fila (instala o driver e mostra o cartão \"Sua impressora está no Windows\")",
        ["usb-sem-fila-argox-admin"] = "Igual ao anterior, mas mudar o nome da impressora pede a aprovação de um administrador (simulada)"
    };

    // A Argox do ensaio real (2026-12-22): mesmo ID de hardware, porta e VID/PID; e o driver que o pacote cria.
    private const string ArgoxQueue = "Argox OS-214 plus series PPLA";
    private const string ArgoxPort = "USB002";
    private static readonly UsbPrintDeviceInfo ArgoxDevice =
        new(ArgoxPort, "Argox OS-214 plus", true, null, null, 0, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A");

    private IReadOnlyList<PrintDeviceInfo> _devices = [];
    private IReadOnlyList<UsbPrintDeviceInfo> _usbDevices = [];
    private IReadOnlyList<UsbProblemDeviceInfo> _usbProblems = [];
    private IReadOnlyList<InstalledPrinterInfo> _installed = [];
    private IReadOnlyList<PrinterStateInfo> _states = [];
    private IReadOnlyList<PrintJobInfo> _jobs = [];
    private IReadOnlyList<NetworkPortInfo> _networkPorts = [];
    private ServiceState _spooler = ServiceState.Running;
    private SourceStatus _failure = SourceStatus.Consulted;
    private bool _renameNeedsAdministrator;

    private DemoPrintingProvider() { }

    /// <summary>Monta o cenário pelo nome; null se o nome não existir.</summary>
    public static DemoPrintingProvider? Create(string name)
    {
        var d = new DemoPrintingProvider();
        d.Healthy();
        switch (name.Trim().ToLowerInvariant())
        {
            case "tudo-ok": break;
            case "usb-identificada": break;
            case "usb-nao-identificada":
                d._usbDevices = [new UsbPrintDeviceInfo("USB001", Usb, true, null, null, 0, [], [], "03F0", "FFFF")];
                break;
            case "usb-fila-diferente": d.ChangeDriver(Usb, NetDriver); break;
            case "usb-sem-driver":
                d._devices = [];
                d._usbDevices = [];
                d._usbProblems = [new UsbProblemDeviceInfo("Dispositivo desconhecido", "03F0", "0001", 28, true)];
                d._installed = d._installed.Where(p => p.Name != Usb).ToList();
                d._states = d._states.Where(s => s.Name != Usb).ToList();
                break;
            case "usb-serial":
                d.ChangeUsb(port: "COM3");
                d._usbDevices = [];
                break;
            case "usb-sem-fila-argox" or "usb-sem-fila-argox-admin":
                d._renameNeedsAdministrator = name.Trim().EndsWith("-admin", StringComparison.OrdinalIgnoreCase);
                // Máquina zerada: só o PDF instalado e a Argox ligada na USB002, saudável, sem fila nenhuma para ela.
                d._devices = [new PrintDeviceInfo("Argox OS-214 plus", @"USBPRINT\ARGOX_OS-214_PLUS_PPLA_203DPI\DEMO", 0)];
                d._usbDevices = [ArgoxDevice];
                d._installed = [new InstalledPrinterInfo(Pdf, "PORTPROMPT:")];
                d._states = [new PrinterStateInfo(Pdf, "PORTPROMPT:", false, 3, 2, true, PdfDriver)];
                d._networkPorts = [];
                break;
            case "spooler-parado": d._spooler = ServiceState.Stopped; break;
            case "pausada": d.ChangeUsb(extended: 8); break;
            case "offline": d.ChangeUsb(extended: 7, workOffline: true); break;
            case "sem-porta": d.ChangeUsb(port: null); break;
            case "erro-dispositivo": d._devices = [new PrintDeviceInfo(Usb, @"USB\VID_03F0&PID_0001\DEMO", 28)]; break;
            case "papel-atolado": d.ChangeUsb(error: 8); break;
            case "pouco-toner": d.ChangeUsb(error: 5); break;
            case "fila-presa": d._jobs = [new PrintJobInfo(Usb, 12, PrintJobStatus.Error)]; break;
            case "padrao-virtual": d.SetDefault(Pdf); break;
            case "sem-impressora":
                d._devices = [];
                d._installed = [new InstalledPrinterInfo(Pdf, "PORTPROMPT:")];
                d._states = [new PrinterStateInfo(Pdf, "PORTPROMPT:", false, 3, 2, true)];
                d._networkPorts = [];
                break;
            case "sem-acesso": d._failure = SourceStatus.PermissionDenied; break;
            case "varias":
                d._spooler = ServiceState.Stopped;
                d.ChangeUsb(extended: 8, error: 8);
                d._jobs = [new PrintJobInfo(Usb, 7, PrintJobStatus.Error), new PrintJobInfo(Usb, 8, PrintJobStatus.Error)];
                break;
            default: return null;
        }
        return d;
    }

    private void Healthy()
    {
        _devices = [new PrintDeviceInfo(Usb, @"USB\VID_03F0&PID_0001\DEMO", 0)];
        // O ID de hardware que o Windows monta a partir do que a impressora envia (20 caracteres + 4 de verificação).
        _usbDevices = [new UsbPrintDeviceInfo("USB001", Usb, true, null, null, 0, [@"USBPRINT\HP_LaserJet_Pro_M4049C3F"], [], "03F0", "0001")];
        _usbProblems = [];
        _installed = [new InstalledPrinterInfo(Usb, "USB001"), new InstalledPrinterInfo(Pdf, "PORTPROMPT:"), new InstalledPrinterInfo(Net, "IP_192.168.0.50")];
        _states =
        [
            new PrinterStateInfo(Usb, "USB001", false, 3, 2, true, UsbDriver),
            new PrinterStateInfo(Pdf, "PORTPROMPT:", false, 3, 2, false, PdfDriver),
            new PrinterStateInfo(Net, "IP_192.168.0.50", false, 3, 2, false, NetDriver)
        ];
        _networkPorts = [new NetworkPortInfo("IP_192.168.0.50", "192.168.0.50", 9100)];
    }

    private void ChangeDriver(string printer, string driver) =>
        _states = _states.Select(s => s.Name == printer ? s with { DriverName = driver } : s).ToList();

    private void ChangeUsb(int extended = 3, bool workOffline = false, int error = 2, string? port = "USB001")
    {
        _states = _states.Select(s => s.Name == Usb
            ? s with { PortName = port, WorkOffline = workOffline, ExtendedStatus = extended, DetectedErrorState = error }
            : s).ToList();
        _installed = _installed.Select(p => p.Name == Usb ? new InstalledPrinterInfo(Usb, port) : p).ToList();
    }

    private void SetDefault(string name) =>
        _states = _states.Select(s => s with { IsDefault = s.Name == name }).ToList();

    /// <summary>"Retoma" a fila nos dados falsos (muda o estado de pausada para ociosa). Não toca no Windows.</summary>
    public Task<ControlResult> ResumeAsync(string printerName, CancellationToken cancellationToken)
    {
        var found = false;
        _states = _states.Select(s =>
        {
            if (!string.Equals(s.Name, printerName, StringComparison.OrdinalIgnoreCase)) return s;
            found = true;
            return s.ExtendedStatus == 8 ? s with { ExtendedStatus = 3 } : s;
        }).ToList();
        return Task.FromResult(found ? new ControlResult(true) : new ControlResult(false, $"não encontrei a impressora '{printerName}'."));
    }

    /// <summary>
    /// Executor elevado "simulado": nenhum aviso do Windows aparece e nada é alterado de verdade. Reiniciar o spooler faz o
    /// serviço dos dados falsos voltar; instalar o driver da Argox cria a fila dela nos dados falsos (nenhum pacote é lido
    /// nem instalado, e a assinatura não é conferida).
    /// </summary>
    public Task<ExecutionResult> RunAsync(string actionId, ActionTarget target, CancellationToken cancellationToken)
    {
        switch (actionId)
        {
            case PrinterActionIds.RestartSpooler:
                _spooler = ServiceState.Running;
                return Task.FromResult(new ExecutionResult(ExecutionOutcome.Done));
            case PrinterActionIds.InstallArgoxDriver when _usbDevices.Contains(ArgoxDevice) && _states.All(s => s.PortName != ArgoxPort):
                return DemoInstallArgoxAsync(cancellationToken);
            case PrinterActionIds.InstallArgoxDriver:
                return Task.FromResult(new ExecutionResult(ExecutionOutcome.Failed, "demonstração: não há Argox sem fila neste cenário."));
            case PrinterActionIds.RenamePrinter when target is { PrinterName: { } from, NewName: { } to }:
                return Task.FromResult(Rename(from, to).Succeeded
                    ? new ExecutionResult(ExecutionOutcome.Done, "demonstração: a aprovação do administrador foi simulada.")
                    : new ExecutionResult(ExecutionOutcome.Failed, $"não encontrei a impressora '{from}'."));
            default:
                return Task.FromResult(new ExecutionResult(ExecutionOutcome.Refused, "essa ação não está na lista de ações permitidas."));
        }
    }

    /// <summary>
    /// A instalação simulada leva alguns segundos e conta o andamento pelo mesmo canal da real, para a tela de progresso ter o
    /// que mostrar. Toda linha diz "(demonstração)": nenhum pacote é lido, nenhuma assinatura é conferida, nada é instalado.
    /// </summary>
    private async Task<ExecutionResult> DemoInstallArgoxAsync(CancellationToken ct)
    {
        // A extração simulada também conta a fração (como a real conta os bytes), para a porcentagem andar.
        ElevatedActivity.Report(ActivityStage.Package, "(demonstração) Tirando o pacote do driver de dentro do Automaxion (95 MB)…");
        for (var part = 1; part <= 10; part++)
        {
            if (ElevatedActivity.HasListeners) await Task.Delay(220, ct);
            ElevatedActivity.ReportFraction(ActivityStage.Package, part / 10.0);
        }
        (ActivityStage Stage, string Text, int Wait)[] steps =
        [
            (ActivityStage.Package, "(demonstração) Pacote do driver da Argox OS-214 plus", 400),
            (ActivityStage.Signature, "(demonstração) Conferindo a assinatura de Argox.cat…", 900),
            (ActivityStage.Signature, "(demonstração) Assinatura válida: Seagull Software, LLC", 500),
            (ActivityStage.Install, "(demonstração) pnputil /add-driver argox.inf /install", 1200),
            (ActivityStage.Install, "(demonstração) Adicionando o pacote de driver: argox.inf", 1500),
            (ActivityStage.Install, "(demonstração) Pacote de driver adicionado com êxito.", 900),
            (ActivityStage.Install, "(demonstração) pnputil terminou com o código 0", 400),
            (ActivityStage.Queue, "(demonstração) Esperando a impressora aparecer no Windows…", 1500),
            (ActivityStage.Queue, $"(demonstração) Fila '{ArgoxQueue}' pronta na {ArgoxPort}", 400),
            (ActivityStage.Done, "(demonstração) Instalação terminada. Agora a conferência relê o Windows.", 300)
        ];
        foreach (var (stage, text, wait) in steps)
        {
            ElevatedActivity.Report(stage, text);
            if (ElevatedActivity.HasListeners) await Task.Delay(wait, ct);
        }
        _installed = [.. _installed, new InstalledPrinterInfo(ArgoxQueue, ArgoxPort)];
        _states = [.. _states, new PrinterStateInfo(ArgoxQueue, ArgoxPort, false, 3, 2, false, ArgoxQueue)];
        return new ExecutionResult(ExecutionOutcome.Done, "demonstração: nenhum driver foi instalado de verdade.");
    }

    /// <summary>"Pode administrar a fila?": no cenário "-admin", não (renomear passa pelo executor simulado, com o aviso no cartão).</summary>
    public Task<bool?> CanAdministerAsync(string printerName, CancellationToken cancellationToken) =>
        Task.FromResult<bool?>(!_renameNeedsAdministrator);

    /// <summary>Renomeia nos dados falsos. No cenário "-admin", como usuário comum o "Windows" nega (como o real negaria).</summary>
    public Task<ControlResult> RenameAsync(string printerName, string newName, CancellationToken cancellationToken) =>
        Task.FromResult(_renameNeedsAdministrator
            ? new ControlResult(false, "o Windows recusou (código 5: acesso negado).", AccessDenied: true)
            : Rename(printerName, newName));

    /// <summary>Marca a padrão nos dados falsos. Não toca no Windows.</summary>
    public Task<ControlResult> SetDefaultAsync(string printerName, CancellationToken cancellationToken)
    {
        if (!_states.Any(s => string.Equals(s.Name, printerName, StringComparison.OrdinalIgnoreCase)))
            return Task.FromResult(new ControlResult(false, $"não encontrei a impressora '{printerName}'."));
        _states = _states.Select(s => s with { IsDefault = string.Equals(s.Name, printerName, StringComparison.OrdinalIgnoreCase) }).ToList();
        return Task.FromResult(new ControlResult(true));
    }

    private ControlResult Rename(string printerName, string newName)
    {
        if (!_states.Any(s => string.Equals(s.Name, printerName, StringComparison.OrdinalIgnoreCase)))
            return new ControlResult(false, $"não encontrei a impressora '{printerName}'.");
        bool Same(string n) => string.Equals(n, printerName, StringComparison.OrdinalIgnoreCase);
        _states = _states.Select(s => Same(s.Name) ? s with { Name = newName } : s).ToList();
        _installed = _installed.Select(p => Same(p.Name) ? p with { Name = newName } : p).ToList();
        return new ControlResult(true);
    }

    /// <summary>Página de teste "simulada": nada é impresso nem enviado a lugar nenhum.</summary>
    public Task<ControlResult> PrintTestPageAsync(string printerName, CancellationToken cancellationToken) =>
        Task.FromResult(_states.Any(s => string.Equals(s.Name, printerName, StringComparison.OrdinalIgnoreCase))
            ? new ControlResult(true)
            : new ControlResult(false, $"não encontrei a impressora '{printerName}'."));

    // Cada consulta devolve o cenário; em "sem-acesso" todas falham do mesmo jeito, como numa negação real.
    private SourceResult<T> Answer<T>(IReadOnlyList<T> items) =>
        _failure == SourceStatus.Consulted
            ? SourceResult<T>.Ok(items)
            : SourceResult<T>.Fail(_failure, "Dados de demonstração: acesso negado simulado.");

    public Task<SourceResult<ServiceInfo>> GetSpoolerServiceAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Answer<ServiceInfo>([new ServiceInfo("Spooler", _spooler, "Auto")]));

    public Task<SourceResult<PrintJobInfo>> GetPrintJobsAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Answer(_jobs));

    public Task<SourceResult<PrinterStateInfo>> GetPrinterStatesAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Answer(_states));

    public Task<SourceResult<DefaultPrinterModeInfo>> GetDefaultPrinterModeAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Answer<DefaultPrinterModeInfo>([new DefaultPrinterModeInfo(false)]));

    public Task<SourceResult<NetworkPortInfo>> GetNetworkPortsAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Answer(_networkPorts));

    public Task<SourceResult<PrintDeviceInfo>> GetPrintDevicesAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Answer(_devices));

    public Task<SourceResult<UsbPrintDeviceInfo>> GetUsbPrintDevicesAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Answer(_usbDevices));

    public Task<SourceResult<UsbProblemDeviceInfo>> GetUsbDevicesWithErrorAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Answer(_usbProblems));

    public Task<SourceResult<InstalledPrinterInfo>> GetInstalledPrintersAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Answer(_installed));
}
