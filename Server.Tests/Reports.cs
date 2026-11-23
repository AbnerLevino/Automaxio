using AutomationPlatform.Contracts;

namespace AutomationPlatform.Server.Tests;

/// <summary>Relatórios de exemplo, no formato que a janela do cliente produz (com linha do tempo).</summary>
public static class Reports
{
    private static readonly DateTimeOffset Start = new(2026, 11, 23, 14, 0, 0, TimeSpan.Zero);

    public static DiagnosticReport Make(
        FlowResult? result = FlowResult.NotResolved,
        ExecutionStatus execution = ExecutionStatus.Completed,
        string client = PainelFactory.Client,
        string machine = "CAIXA-01",
        string? printer = "Elgin I9",
        bool demo = false,
        Guid? id = null,
        string? causeCode = "printer.paused",
        int? rating = null,
        IReadOnlyList<TimelineEntry>? timeline = null,
        DateTimeOffset? started = null)
    {
        var entries = timeline ?? DefaultTimeline(printer, causeCode, result);
        var start = started ?? Start;
        return new DiagnosticReport
        {
            ReportId = id ?? Guid.NewGuid(),
            Origin = new ReportOrigin(client, machine, "1.0.0", demo),
            DiagnosticId = "printing.not-printing",
            ExecutionStatus = execution,
            OverallStatus = causeCode is null ? OverallStatus.NoProblemDetected : OverallStatus.ProblemConfirmed,
            StartedAtUtc = start,
            CompletedAtUtc = start.AddMinutes(2),
            Summary = "Resumo do atendimento.",
            Closing = result is { } r ? new FlowClosing(r, ClosingBasis.None, $"Fechamento: {r}.") : null,
            Feedback = rating is { } n ? new ServiceFeedback(n, null) : null,
            Timeline = entries
        };
    }

    public static IReadOnlyList<TimelineEntry> DefaultTimeline(string? printer, string? causeCode, FlowResult? result)
    {
        var list = new List<TimelineEntry>
        {
            new(Start, TimelineKind.Narration, "Vou olhar o que está acontecendo."),
            new(Start.AddSeconds(5), TimelineKind.PrintersFound, "Impressoras encontradas.",
                Data(("count", printer is null ? "1" : "2"), ("physical", printer), ("virtual", "Microsoft Print to PDF"), ("default", printer)))
        };
        if (causeCode is not null)
            list.Add(new(Start.AddSeconds(10), TimelineKind.CauseFound, "Impressora pausada: a fila está pausada.",
                Data(("code", causeCode), ("title", "Impressora pausada"), ("printer", printer))));
        else
            list.Add(new(Start.AddSeconds(10), TimelineKind.NoCauseFound, "Não encontrei nenhum problema."));
        if (result is { } r)
            list.Add(new(Start.AddSeconds(30), TimelineKind.Closing, $"Fechamento: {r}.", Data(("result", r.ToString()), ("basis", "None"))));
        return list;
    }

    public static IReadOnlyDictionary<string, string> Data(params (string Key, string? Value)[] pairs) =>
        pairs.Where(p => p.Value is not null).ToDictionary(p => p.Key, p => p.Value!);
}
