using System.Net.Http;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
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

    public static string AppVersion => typeof(AppComposition).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>A cada quanto tempo a caixa de saída tenta enviar o que ficou para trás.</summary>
    public static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(5);

    private static IReportSink CreateSink()
    {
        if (Config.Reporting is not { } reporting || Origin is not { } origin) return new InMemoryReportSink();

        var outbox = new ReportOutbox(ReportOutbox.DefaultFolder);
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        // Um rascunho só é considerado morto bem depois do limite de inatividade, para não competir com o atendimento vivo.
        var sender = new OutboxSender(outbox, new ReportUploader(http, reporting), Config.InactivityLimit + TimeSpan.FromMinutes(5));
        return new OutboxReportSink(outbox, sender, origin);
    }

    public static DiagnosticRegistry CreateRegistry() =>
        DemoName is null
            ? PrintingComposition.CreateRegistry()
            : PrintingComposition.CreateDemoRegistry(DemoName)
              ?? throw new InvalidOperationException(
                  $"Cenário de demonstração desconhecido: '{DemoName}'. Use um destes: {string.Join(", ", DemoPrintingProvider.Scenarios.Keys)}.");

    /// <summary>
    /// O fluxo guiado "Impressora não imprime", com as correções que a automação já sabe fazer (hoje: retomar a
    /// impressora pausada). As causas sem correção disponível vão para o suporte. A auditoria fica em memória.
    /// </summary>
    public static GuidedNotPrintingFlow CreateGuidedFlow(IUserInteraction user)
    {
        var parts = DemoName is null
            ? PrintingComposition.CreateGuidedParts()
            : PrintingComposition.CreateDemoGuidedParts(DemoName)
              ?? throw new InvalidOperationException(
                  $"Cenário de demonstração desconhecido: '{DemoName}'. Use um destes: {string.Join(", ", DemoPrintingProvider.Scenarios.Keys)}.");
        return new GuidedNotPrintingFlow(parts.Scenario, new ActionCatalog(parts.Actions),
            new RemediationPipeline(new InMemoryAuditLog()), user);
    }

    private static string? ReadDemoName()
    {
        var args = Environment.GetCommandLineArgs();
        var at = Array.FindIndex(args, a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase));
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : Environment.GetEnvironmentVariable("ASSISTENTE_DEMO");
    }
}
