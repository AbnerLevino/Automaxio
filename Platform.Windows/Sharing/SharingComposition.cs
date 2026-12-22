using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Sharing;

namespace AutomationPlatform.Platform.Windows.Sharing;

/// <summary>Tudo que os três fluxos do compartilhamento precisam, montado sobre o Windows de verdade ou sobre dados falsos (demonstração).</summary>
/// <param name="IsAdministrator">O programa está com poder de administrador? Os fluxos avisam logo quando não, em vez de deixar cada passo falhar.</param>
/// <param name="QueueNameFor">O nome da fila local de uma impressora conectada (<c>\\servidor\nome</c>); na demonstração, uma fila falsa que existe.</param>
public sealed record SharingParts(
    KnowledgeTable Table, ISharingSystem System, IUndoJournal Journal, ISharedPrinterNetwork Network,
    IPrinterSharing Sharing, INetworkInfo Info, IPrintSystemProvider Printing, IPrinterControl Control, Func<string, string> QueueNameFor,
    Func<bool> IsAdministrator, INetworkProbe Probe);

public static class SharingComposition
{
    /// <summary>Sobre o Windows de verdade. O histórico fica em <c>%ProgramData%\Automaxion</c>.</summary>
    public static SharingParts Create()
    {
        var table = KnowledgeTable.Default;
        return new SharingParts(
            table, new WindowsSharingSystem(), new FileUndoJournal(FileUndoJournal.DefaultPath),
            new Win32SharedPrinterNetwork(), new WmiPrinterSharing(), new WindowsNetworkInfo(),
            new WmiPrintSystemProvider(), new WmiPrinterControl(), unc => unc,
            () => new Elevation.WindowsElevationProbe().IsElevated, new WindowsNetworkProbe());
    }

    /// <summary>
    /// Sobre dados falsos: um "Windows" em memória e uma rede que erra como o cenário manda (<see cref="DemoSharingNetwork.Scenarios"/>).
    /// Nada toca o computador nem o disco. Null se o cenário não existe.
    /// </summary>
    public static SharingParts? CreateDemo(string scenario)
    {
        if (!DemoSharingNetwork.IsScenario(scenario)) return null;
        var table = KnowledgeTable.Default;
        var system = new InMemorySharingSystem();
        var printing = DemoPrintingProvider.Create("tudo-ok")!;
        var probe = new DemoNetworkProbe { Domain = scenario == "dominio", ClosedPortChecks = scenario == "445-fechada" ? 1 : 0 };
        if (scenario == "servidor-modo-conta") system.CreateUser(SharingStepRunner.SupportAccountName, "demonstracao");
        var sharing = new DemoPrinterSharing("HP LaserJet (demo)", "Epson de Rede (demo)", "Microsoft Print to PDF");
        return new SharingParts(
            table, system, new InMemoryUndoJournal(), new DemoSharingNetwork(system, scenario, sharing),
            sharing, new FixedNetworkInfo(), printing, printing, _ => "HP LaserJet (demo)",
            () => true,   // a demonstração não muda nada de verdade: não precisa de administrador
            probe);
    }
}
