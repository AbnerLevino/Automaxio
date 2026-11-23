using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Api.Ingestion;

/// <summary>
/// As colunas que a lista do painel precisa, tiradas do relatório. Só lê o que a automação registrou: se um fato não
/// está no relatório, a coluna fica vazia (o painel mostra "não identificada"), nunca é inventada.
/// </summary>
public sealed record ReportFacts(
    string? PrinterName, string? CauseCode, string? CauseTitle, AutomationResult Result, int? Rating, string Summary,
    string? DriverName = null, string? DriverVersion = null, string? DriverManufacturer = null)
{
    private const string Separator = " | ";

    public static ReportFacts From(DiagnosticReport report)
    {
        var printer = MainPrinter(report);
        var driver = printer is null ? null : DriverOf(report, printer);
        return new(
            printer,
            LastCause(report)?.GetValueOrDefault("code"),
            LastCause(report)?.GetValueOrDefault("title") ?? (HasNoCause(report) ? "Nenhuma causa encontrada" : null),
            ResultOf(report),
            report.Feedback?.Rating,
            report.Closing?.Message ?? report.Summary,
            driver?.GetValueOrDefault("driver"),
            driver?.GetValueOrDefault("version"),
            driver?.GetValueOrDefault("manufacturer"));
    }

    /// <summary>O driver que a automação leu para aquela impressora (a leitura mais recente, se houve conferência).</summary>
    private static IReadOnlyDictionary<string, string>? DriverOf(DiagnosticReport report, string printer) =>
        report.Timeline.LastOrDefault(e => e.Kind == TimelineKind.DriverFound
            && string.Equals(e.Data?.GetValueOrDefault("printer"), printer, StringComparison.OrdinalIgnoreCase))?.Data;

    /// <summary>
    /// Traduz o relatório para o resultado do painel. Falha de execução vem primeiro; depois o fechamento do fluxo;
    /// sem fechamento, cancelamento é abandono (o atendimento parou no meio) e o resto é inconclusivo.
    /// </summary>
    public static AutomationResult ResultOf(DiagnosticReport report)
    {
        if (report.ExecutionStatus is ExecutionStatus.Failed or ExecutionStatus.TimedOut or ExecutionStatus.PermissionDenied)
            return AutomationResult.Failed;

        return report.Closing?.Result switch
        {
            FlowResult.Resolved => AutomationResult.Resolved,
            FlowResult.NotResolved => AutomationResult.NotResolved,
            FlowResult.Inconclusive => AutomationResult.Inconclusive,
            FlowResult.Cancelled => AutomationResult.CancelledByUser,
            FlowResult.Abandoned => AutomationResult.Abandoned,
            _ => report.ExecutionStatus == ExecutionStatus.Cancelled ? AutomationResult.Abandoned : AutomationResult.Inconclusive
        };
    }

    /// <summary>Como o chamado nasce no suporte: resolvido fecha sozinho, cancelado fica fora da fila, o resto espera alguém.</summary>
    public static SupportStatus InitialStatus(AutomationResult result) => result switch
    {
        AutomationResult.Resolved => SupportStatus.ClosedAutomatically,
        AutomationResult.CancelledByUser => SupportStatus.CancelledByUser,
        _ => SupportStatus.AwaitingSupport
    };

    /// <summary>
    /// A impressora do atendimento, na ordem de força da evidência: a da causa encontrada; a que o usuário escolheu;
    /// a que recebeu uma correção; a única física da máquina; a física que é padrão.
    /// </summary>
    private static string? MainPrinter(DiagnosticReport report)
    {
        if (LastCause(report)?.GetValueOrDefault("printer") is { Length: > 0 } fromCause) return fromCause;

        var chosen = report.Timeline
            .Where(e => e is { Kind: TimelineKind.Answer } && e.Data?.GetValueOrDefault("type") == "choose")
            .Select(e => e.Data!.GetValueOrDefault("answer"))
            .LastOrDefault(a => a is not (null or "*" or "cancel"));
        if (chosen is not null) return chosen;

        if (report.Actions.LastOrDefault(a => a.PrinterName is not null)?.PrinterName is { } fromAction) return fromAction;

        var found = report.Timeline.LastOrDefault(e => e.Kind == TimelineKind.PrintersFound)?.Data;
        var physical = found?.GetValueOrDefault("physical")?.Split(Separator, StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (physical.Length == 1) return physical[0];
        return found?.GetValueOrDefault("default") is { } byDefault && physical.Contains(byDefault) ? byDefault : null;
    }

    private static IReadOnlyDictionary<string, string>? LastCause(DiagnosticReport report) =>
        report.Timeline.LastOrDefault(e => e.Kind == TimelineKind.CauseFound)?.Data;

    private static bool HasNoCause(DiagnosticReport report) =>
        report.Timeline.Any(e => e.Kind == TimelineKind.NoCauseFound);
}
