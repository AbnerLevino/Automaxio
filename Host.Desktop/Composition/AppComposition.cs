using System.Net.Http;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Sharing;
using AutomationPlatform.Engine;
using AutomationPlatform.Host.Desktop.Chat;
using AutomationPlatform.Host.Desktop.Reporting;
using AutomationPlatform.Platform.Windows;

namespace AutomationPlatform.Host.Desktop.Composition;

/// <summary>
/// Onde a janela decide com o que vai trabalhar: o Windows de verdade ou dados falsos (modo demonstração),
/// e em que ritmo a conversa corre. Só leitura de argumentos e variáveis de ambiente; sem tela.
/// </summary>
public static class AppComposition
{
    /// <summary>Modo demonstração: "--demo &lt;cenario&gt;" (ou ASSISTENTE_DEMO) troca o Windows por dados falsos. Null = Windows real.</summary>
    public static string? DemoName { get; } = ReadDemoName();

    /// <summary>ASSISTENTE_RITMO=instantaneo existe só para os testes automáticos da janela.</summary>
    public static ChatPacing Pacing { get; } =
        Environment.GetEnvironmentVariable("ASSISTENTE_RITMO") == "instantaneo" ? ChatPacing.Instant : ChatPacing.Natural;

    /// <summary>A configuração da instalação (envio ao painel e tempo de inatividade).</summary>
    public static DesktopConfig Config { get; } = DesktopConfig.Load(AppContext.BaseDirectory, Environment.GetEnvironmentVariable);

    /// <summary>
    /// Para onde vão os relatórios dos atendimentos encerrados. Com o envio configurado: a caixa de saída, que entrega
    /// ao painel do suporte. Sem configuração: só a memória, como antes (nada sai da máquina).
    /// </summary>
    public static IReportSink ReportSink { get; } = CreateSink();

    /// <summary>O destino com envio, quando configurado (a janela usa para rascunhos e para dizer "foram enviados").</summary>
    public static OutboxReportSink? Outbox => ReportSink as OutboxReportSink;

    /// <summary>De onde os relatórios saem: cliente configurado, nome da máquina, versão e se é demonstração.</summary>
    public static ReportOrigin? Origin => Config.Reporting is { } r
        ? new ReportOrigin(r.ClientCode, Environment.MachineName, AppVersion, IsDemo: DemoName is not null)
        : null;

    /// <summary>O programa já roda como administrador (exe "sempre administrador"): as correções não pedem outro aviso do Windows.</summary>
    public static bool IsAdministrator { get; } = new AutomationPlatform.Platform.Windows.Elevation.WindowsElevationProbe().IsElevated;

    public static string AppVersion => typeof(AppComposition).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>A cada quanto tempo a caixa de saída tenta enviar o que ficou para trás.</summary>
    public static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(5);

    /// <summary>O destino sem envio (exe levado ao cliente sozinho): o relatório fica numa pasta do perfil para o técnico copiar.</summary>
    public static LocalReportSink? Local => ReportSink as LocalReportSink;

    private static IReportSink CreateSink()
    {
        if (Config.Reporting is not { } reporting || Origin is not { } origin)
            return DemoName is null ? new LocalReportSink(new ReportOutbox(LocalReportSink.DefaultFolder)) : new InMemoryReportSink();

        var outbox = new ReportOutbox(ReportOutbox.DefaultFolder);
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        // Um rascunho só é considerado morto bem depois do limite de inatividade, para não competir com o atendimento vivo.
        var sender = new OutboxSender(outbox, new ReportUploader(http, reporting), Config.InactivityLimit + TimeSpan.FromMinutes(5));
        return new OutboxReportSink(outbox, sender, origin);
    }

    /// <summary>
    /// O prefixo dos cenários de demonstração do compartilhamento: <c>--demo compartilhar-rodada2</c>. Nesses, o compartilhamento
    /// roda sobre o "Windows falso" e a rede falsa com esse cenário, e o "Impressora não imprime" usa o cenário "tudo-ok".
    /// </summary>
    public const string SharingDemoPrefix = "compartilhar-";

    /// <summary>O cenário do compartilhamento na demonstração (conecta, rodada2, pacote ou falha); null = sem demonstração do compartilhamento.</summary>
    public static string? SharingDemoName =>
        DemoName is { } name && name.StartsWith(SharingDemoPrefix, StringComparison.OrdinalIgnoreCase) ? name[SharingDemoPrefix.Length..].ToLowerInvariant() : null;

    /// <summary>O cenário do "Impressora não imprime": o escolhido, ou um que não atrapalha quando a demonstração é do compartilhamento.</summary>
    private static string? PrintingDemoName => SharingDemoName is not null ? "tudo-ok" : DemoName;

    private static Platform.Windows.Sharing.SharingParts? _sharing;

    /// <summary>As peças do compartilhamento (Windows real ou falso), criadas uma vez: o diário e o "Windows falso" precisam ser os mesmos nos três fluxos.</summary>
    private static Platform.Windows.Sharing.SharingParts Sharing => _sharing ??=
        SharingDemoName is { } scenario
            ? Platform.Windows.Sharing.SharingComposition.CreateDemo(scenario)
              ?? throw new InvalidOperationException($"Cenário de compartilhamento desconhecido: '{scenario}'. Use um destes: {string.Join(", ", DemoSharingNetwork.Scenarios)}.")
            : Platform.Windows.Sharing.SharingComposition.Create();

    /// <summary>O fluxo do computador que TEM a impressora: compartilha e prepara este computador para receber conexões.</summary>
    public static GuidedShareServerFlow CreateShareServerFlow(IUserInteraction user) =>
        new(Sharing.Printing, Sharing.Sharing, Sharing.Info, Sharing.Table, new SharingStepRunner(Sharing.System, Sharing.Journal, Sharing.Table),
            new RemediationPipeline(new InMemoryAuditLog()), new ActionCatalog([new PrintTestPageAction(Sharing.Printing, Sharing.Control)]), Sharing.Probe, Sharing.System, Sharing.Journal, Sharing.Network, user,
            isAdministrator: Sharing.IsAdministrator);

    /// <summary>O fluxo do computador que VAI IMPRIMIR: conecta à impressora de outro computador, tratando os erros no caminho.</summary>
    public static GuidedConnectFlow CreateConnectFlow(IUserInteraction user) =>
        new(Sharing.Network, Sharing.Info, Sharing.Table, context => new RulesTablePolicy(Sharing.Table, context),
            (server, credentials) => new SharingStepRunner(Sharing.System, Sharing.Journal, Sharing.Table, null, server, credentials),
            new ActionCatalog([new PrintTestPageAction(Sharing.Printing, Sharing.Control)]), new RemediationPipeline(new InMemoryAuditLog()),
            Sharing.QueueNameFor, Sharing.Probe, Sharing.System, user, isAdministrator: Sharing.IsAdministrator);

    /// <summary>"Restaurar proteções": desfaz o que o diário guardou.</summary>
    public static GuidedRestoreFlow CreateRestoreFlow(IUserInteraction user) =>
        new(Sharing.Journal, Sharing.System, Sharing.Table, user, isAdministrator: Sharing.IsAdministrator, sharing: Sharing.Sharing);

    public static DiagnosticRegistry CreateRegistry() =>
        PrintingDemoName is null
            ? PrintingComposition.CreateRegistry()
            : PrintingComposition.CreateDemoRegistry(PrintingDemoName)
              ?? throw new InvalidOperationException(
                  $"Cenário de demonstração desconhecido: '{DemoName}'. Use um destes: {string.Join(", ", DemoPrintingProvider.Scenarios.Keys)}.");

    /// <summary>
    /// O fluxo guiado "Impressora não imprime", com as correções que a automação já sabe fazer (hoje: retomar a
    /// impressora pausada). As causas sem correção disponível vão para o suporte. A auditoria fica em memória.
    /// </summary>
    public static GuidedNotPrintingFlow CreateGuidedFlow(IUserInteraction user)
    {
        var parts = PrintingDemoName is null
            ? PrintingComposition.CreateGuidedParts()
            : PrintingComposition.CreateDemoGuidedParts(PrintingDemoName)
              ?? throw new InvalidOperationException(
                  $"Cenário de demonstração desconhecido: '{DemoName}'. Use um destes: {string.Join(", ", DemoPrintingProvider.Scenarios.Keys)}.");
        return new GuidedNotPrintingFlow(parts.Scenario, new ActionCatalog(parts.Actions),
            new RemediationPipeline(new InMemoryAuditLog()), user, installed: parts.Installed);
    }

    private static string? ReadDemoName()
    {
        var args = Environment.GetCommandLineArgs();
        var at = Array.FindIndex(args, a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase));
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : Environment.GetEnvironmentVariable("ASSISTENTE_DEMO");
    }
}
