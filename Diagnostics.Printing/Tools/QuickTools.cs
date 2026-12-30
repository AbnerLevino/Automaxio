namespace AutomationPlatform.Diagnostics.Printing.Tools;

/// <summary>Onde o atalho aparece no menu "Mais" do cinto de utilidades.</summary>
public enum QuickToolGroup
{
    /// <summary>Sobre a impressora escolhida no atendimento (fila, propriedades...).</summary>
    Printer,
    /// <summary>Telas do Windows para ver e configurar impressoras, sem administrador.</summary>
    Windows,
    /// <summary>Ferramentas do Windows que abrem como administrador.</summary>
    WindowsAdmin,
    /// <summary>Coisas do próprio Automaxion.</summary>
    Automaxion
}

/// <param name="Id">Identificador fixo; é o que vai para o relatório quando o atalho é aberto.</param>
/// <param name="Hint">Texto curto à direita no menu (ex.: "Spooler"); null = nenhum.</param>
/// <param name="NeedsPrinter">Só funciona com uma impressora escolhida (abre direto nela).</param>
/// <param name="Admin">Abre como administrador (o menu mostra o escudo).</param>
/// <param name="ToolbarLabel">Rótulo curto quando fica à vista na barra; null = só no menu "Mais".</param>
public sealed record QuickTool(
    string Id, string Label, string? Hint, QuickToolGroup Group, bool NeedsPrinter, bool Admin, string? ToolbarLabel = null);

/// <summary>
/// A lista fixa do cinto de utilidades: atalhos para telas e ferramentas do Windows, sem sair do Automaxion. Só a lista;
/// o comando de cada um fica em <c>Platform.Windows</c> (<c>ToolCommands</c>) e é sempre fixo. Desenho e riscos:
/// <c>docs/superpowers/specs/2026-12-30-redesenho-macos-design.md</c> e <c>docs/SECURITY.md</c> ("Cinto de utilidades").
/// </summary>
public static class QuickTools
{
    public const string PrintersSettings = "tools.printers-settings";
    public const string DevicesAndPrinters = "tools.devices-and-printers";
    public const string Queue = "tools.queue";
    public const string Properties = "tools.printer-properties";
    public const string Preferences = "tools.printing-preferences";
    public const string WindowsTestPage = "tools.windows-test-page";
    public const string DeviceManager = "tools.device-manager";
    public const string Services = "tools.services";
    public const string PrintManagement = "tools.print-management";
    public const string EventsOperational = "tools.events-operational";
    public const string EventsAdmin = "tools.events-admin";
    public const string ReportsFolder = "tools.reports-folder";

    public static IReadOnlyList<QuickTool> All { get; } =
    [
        new(Queue, "Fila de impressão", "trabalhos", QuickToolGroup.Printer, NeedsPrinter: true, Admin: false, ToolbarLabel: "Fila"),
        new(Properties, "Propriedades da impressora", null, QuickToolGroup.Printer, NeedsPrinter: true, Admin: false, ToolbarLabel: "Propriedades"),
        new(Preferences, "Preferências de impressão", "etiqueta, método", QuickToolGroup.Printer, NeedsPrinter: true, Admin: false),
        new(WindowsTestPage, "Página de teste do Windows", null, QuickToolGroup.Printer, NeedsPrinter: true, Admin: false),
        new(PrintersSettings, "Impressoras e scanners", "Configurações", QuickToolGroup.Windows, NeedsPrinter: false, Admin: false, ToolbarLabel: "Impressoras"),
        new(DevicesAndPrinters, "Dispositivos e Impressoras", "Painel de Controle", QuickToolGroup.Windows, NeedsPrinter: false, Admin: false, ToolbarLabel: "Impressoras"),
        new(DeviceManager, "Gerenciador de Dispositivos", null, QuickToolGroup.WindowsAdmin, NeedsPrinter: false, Admin: true),
        new(Services, "Serviços", "Spooler", QuickToolGroup.WindowsAdmin, NeedsPrinter: false, Admin: true),
        new(PrintManagement, "Gerenciamento de Impressão", null, QuickToolGroup.WindowsAdmin, NeedsPrinter: false, Admin: true),
        new(EventsOperational, "Eventos de impressão: operacional", "cada trabalho", QuickToolGroup.WindowsAdmin, NeedsPrinter: false, Admin: true),
        new(EventsAdmin, "Eventos de impressão: administrador", "erros do spooler", QuickToolGroup.WindowsAdmin, NeedsPrinter: false, Admin: true),
        new(ReportsFolder, "Abrir a pasta dos relatórios", null, QuickToolGroup.Automaxion, NeedsPrinter: false, Admin: false)
    ];

    /// <summary>A primeira build do Windows 11 (o Windows 10 vai até a 19045).</summary>
    public const int Windows11FirstBuild = 22000;

    public static bool IsWindows11(int build) => build >= Windows11FirstBuild;

    /// <summary>
    /// Os que ficam à vista na barra, na ordem da lista. O "Impressoras" depende do Windows: no 11 abre as Configurações (é onde
    /// o 11 gerencia impressoras), no 10 e anteriores abre o Painel de Controle. O outro continua no menu "Mais".
    /// </summary>
    public static IReadOnlyList<QuickTool> ToolbarFor(int build) =>
        All.Where(t => t.ToolbarLabel is not null && t.Id != (IsWindows11(build) ? DevicesAndPrinters : PrintersSettings)).ToList();

    /// <summary>
    /// Onde o Windows gerencia impressoras, para o "Impressoras" da barra. No 11 são dois lugares (as Configurações e o painel
    /// clássico), e a barra mostra os dois ao passar o mouse; no 10 e anteriores só o Painel de Controle, aberto direto.
    /// </summary>
    public static IReadOnlyList<QuickTool> PrinterPanels(int build) =>
        IsWindows11(build) ? [Find(PrintersSettings)!, Find(DevicesAndPrinters)!] : [Find(DevicesAndPrinters)!];

    public static QuickTool? Find(string id) => All.FirstOrDefault(t => t.Id == id);

    /// <summary>Por que o atalho não pode abrir agora; null = pode.</summary>
    public static string? Unavailable(QuickTool tool, string? printer) =>
        tool.NeedsPrinter && string.IsNullOrWhiteSpace(printer) ? "Escolha uma impressora primeiro." : null;
}
