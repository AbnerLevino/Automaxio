using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Engine;
using AutomationPlatform.Platform.Windows.Elevation;

namespace AutomationPlatform.Platform.Windows;

/// <summary>
/// Monta os diagnósticos de impressão com as fontes de dados reais do Windows (WMI).
/// Um só lugar para o terminal e a janela, assim os dois oferecem exatamente os mesmos diagnósticos.
/// </summary>
public static class PrintingComposition
{
    public static DiagnosticRegistry CreateRegistry() =>
        CreateRegistry(new WmiPrintSystemProvider(), new WmiPrintDeviceProvider(), new WindowsPrinterConnectionProvider());

    /// <summary>Mesmos diagnósticos sobre dados falsos (modo demonstração); null se o cenário não existe.</summary>
    public static DiagnosticRegistry? CreateDemoRegistry(string scenario) =>
        DemoPrintingProvider.Create(scenario) is { } demo ? CreateRegistry(demo, demo, demo) : null;

    /// <summary>
    /// O que o fluxo guiado usa: o cenário "Impressora não imprime" e as correções que a automação sabe fazer.
    /// Os dois leem da MESMA fonte, senão a verificação posterior de uma correção não enxergaria o efeito dela.
    /// </summary>
    /// <para><paramref name="Installed"/> = o que o cartão "Sua impressora está no Windows" usa; null = sem cartão.</para>
    public sealed record GuidedParts(NotPrintingScenario Scenario, IReadOnlyList<IRemediationAction> Actions, InstalledPrinterTools? Installed = null);

    /// <summary>
    /// Sobre o Windows de verdade. As ações que exigem administrador passam pelo executor elevado, que só roda se estiver
    /// numa pasta protegida; para desenvolvimento, AUTOMAXION_DEV_ELEVATED=1 libera uma pasta comum (com aviso no resultado).
    /// </summary>
    public static GuidedParts CreateGuidedParts() =>
        CreateGuidedParts(
            new WmiPrintSystemProvider(), new WmiPrintDeviceProvider(), new WindowsPrinterConnectionProvider(), new WmiPrinterControl(), CreateElevatedExecutor());

    /// <summary>Sobre dados falsos (modo demonstração: até as correções, e a "aprovação do administrador", só mudam os dados falsos); null se o cenário não existe.</summary>
    public static GuidedParts? CreateDemoGuidedParts(string scenario) =>
        DemoPrintingProvider.Create(scenario) is { } demo ? CreateGuidedParts(demo, demo, demo, demo, demo) : null;

    /// <summary>
    /// Quem executa as ações que exigem administrador. Se o programa JÁ roda como administrador (exe "sempre administrador"),
    /// faz aqui dentro, sem outro processo e sem outro aviso; senão, usa o executor separado, que abre o aviso do Windows.
    /// </summary>
    private static IElevatedExecutor CreateElevatedExecutor() =>
        new WindowsElevationProbe().IsElevated
            ? new InProcessElevatedExecutor(new ElevatedActionRunner(
                new WmiServiceControl(), new WindowsElevationProbe(), DriverInstallParts.CreateDefault(), PrinterAdminParts.CreateDefault()))
            : CreateLauncher();

    private static ElevatedProcessLauncher CreateLauncher() => new(
        ElevatedProcessLauncher.DefaultExecutablePath(), new WindowsElevatedProcessRunner(), new WindowsAclReader(),
        new ElevatedLaunchOptions(AllowUnprotectedFolder: Environment.GetEnvironmentVariable("AUTOMAXION_DEV_ELEVATED") == "1"));

    private static GuidedParts CreateGuidedParts(
        IPrintSystemProvider system, IPrintDeviceProvider devices, IPrinterConnectionProvider connection, IPrinterControl control, IElevatedExecutor elevated) =>
        new(NotPrintingScenario.Create(system, devices, connection),
            [
                new ResumePrinterAction(system, control), new PrintTestPageAction(system, control), new RestartSpoolerAction(system, elevated),
                .. DriverActions(system, connection, elevated)
            ],
            control is IPrinterSettings settings ? new InstalledPrinterTools(system, connection, settings, elevated) : null);

    /// <summary>Uma ação de instalar driver por pacote do catálogo, só para as ações que estão na lista fixa do executor elevado.</summary>
    private static IEnumerable<IRemediationAction> DriverActions(
        IPrintSystemProvider system, IPrinterConnectionProvider connection, IElevatedExecutor elevated) =>
        DriverCatalog.Default.Models
            .Where(m => m.Package is { } p && ElevatedProtocol.AllowedActions.Contains(p.ActionId, StringComparer.Ordinal))
            .Select(m => new InstallDriverAction(m, system, connection, elevated));

    private static DiagnosticRegistry CreateRegistry(
        IPrintSystemProvider systemProvider, IPrintDeviceProvider deviceProvider, IPrinterConnectionProvider connectionProvider)
    {
        var registry = new DiagnosticRegistry();
        registry.Register(NotPrintingScenario.Create(systemProvider, deviceProvider, connectionProvider));
        registry.Register(FullPrintingDiagnostic.Create(systemProvider, deviceProvider, connectionProvider));
        registry.Register(new PrinterRecognitionDiagnostic(deviceProvider));
        registry.Register(new CheckDiagnostic<IReadOnlyList<PrintDeviceInfo>>(new DeviceErrorCheck(deviceProvider)));
        registry.Register(new CheckDiagnostic<DefaultPrinterFacts>(new DefaultPrinterCheck(systemProvider)));
        registry.Register(new CheckDiagnostic<IReadOnlyList<PrinterPortInfo>>(new PortCheck(systemProvider)));
        registry.Register(new CheckDiagnostic<ServiceInfo>(new SpoolerCheck(systemProvider)));
        registry.Register(new CheckDiagnostic<IReadOnlyList<PrinterQueueSummary>>(new QueueCheck(systemProvider)));
        registry.Register(new CheckDiagnostic<IReadOnlyList<PrinterAssessment>>(new PrinterStateCheck(systemProvider)));
        registry.Register(new CheckDiagnostic<IReadOnlyList<PrinterDriverFacts>>(new DriverCheck(systemProvider)));
        return registry;
    }
}
