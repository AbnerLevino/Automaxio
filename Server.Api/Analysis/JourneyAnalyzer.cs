using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Api.Analysis;

/// <summary>Um atendimento para analisar: o número, o que a automação concluiu e o relatório inteiro.</summary>
public sealed record JourneyInput(int Number, AutomationResult Result, DiagnosticReport Report);

/// <summary>
/// Quanto tempo algo levou. <see cref="MedianSeconds"/> fica nulo com menos de <see cref="JourneyAnalyzer.MinSample"/> amostras:
/// o painel mostra "poucos dados" em vez de uma mediana que parece estatística.
/// </summary>
public sealed record Timing(int Samples, double? MedianSeconds);

/// <summary>Um passo do fluxo (uma verificação). Os quatro números contam atendimentos, não vezes.</summary>
/// <param name="Arrived">Quantos chegaram a começar este passo.</param>
/// <param name="Continued">Quantos terminaram o passo e tiveram mais alguma coisa depois (não foram interrompidos ali).</param>
/// <param name="StoppedHere">Quantos cancelaram ou abandonaram com este passo como último lugar.</param>
public sealed record StepStat(string Key, string Label, int Arrived, int Continued, int StoppedHere, Timing Duration);

public sealed record AnswerCount(string Answer, int Count);

/// <summary>Uma pergunta ao usuário, com as respostas e o tempo até responder.</summary>
/// <param name="Type">confirm, choose, physical (pedido físico: demora por natureza) ou resolved.</param>
public sealed record QuestionStat(
    string Key, string Type, string Text, int Asked, int Answered, int StoppedHere,
    IReadOnlyList<AnswerCount> Answers, Timing ResponseTime);

public sealed record JourneyAnalysis(
    int Attendances, int WithoutTimeline, IReadOnlyList<StepStat> Steps, IReadOnlyList<QuestionStat> Questions);

/// <summary>
/// Lê a linha do tempo de cada atendimento e conta o que aconteceu em cada passo e em cada pergunta. É uma classe só de
/// cálculo: não conhece banco, relógio nem HTTP, então o teste monta as linhas do tempo na mão.
/// Só usa o que o relatório registrou; relatório sem linha do tempo (anterior à 1.4) é contado à parte.
/// </summary>
public static class JourneyAnalyzer
{
    /// <summary>Menos amostras que isso e o tempo não é mostrado.</summary>
    public const int MinSample = 5;

    public static JourneyAnalysis Analyze(IReadOnlyList<JourneyInput> inputs)
    {
        var steps = new Dictionary<string, StepAccumulator>();
        var questions = new Dictionary<string, QuestionAccumulator>();
        var withoutTimeline = 0;

        foreach (var input in inputs)
        {
            // Narração e nota técnica não dizem em que ponto da jornada a pessoa estava.
            var entries = input.Report.Timeline
                .Where(e => e.Kind is not (TimelineKind.Narration or TimelineKind.TechnicalNote)).ToList();
            if (input.Report.Timeline.Count == 0) { withoutTimeline++; continue; }

            Walk(input, entries, steps, questions);
        }

        return new JourneyAnalysis(
            inputs.Count,
            withoutTimeline,
            steps.Values.OrderBy(s => s.Order).ThenBy(s => s.Key, StringComparer.Ordinal).Select(s => s.ToStat()).ToList(),
            questions.Values.OrderByDescending(q => q.Asked).ThenBy(q => q.Key, StringComparer.Ordinal).Select(q => q.ToStat()).ToList());
    }

    private static void Walk(
        JourneyInput input, List<TimelineEntry> entries,
        Dictionary<string, StepAccumulator> steps, Dictionary<string, QuestionAccumulator> questions)
    {
        var startedAt = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var arrived = new HashSet<string>(StringComparer.Ordinal);
        var lastFinishedIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        (string Key, DateTimeOffset At)? pending = null;
        (bool IsStep, string Key)? location = null;

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            switch (entry.Kind)
            {
                case TimelineKind.StepStarted when Value(entry, "step") is { } key:
                {
                    var step = Step(steps, key, entry.Text, order: arrived.Count);
                    if (arrived.Add(key)) step.Arrived++;
                    startedAt[key] = entry.AtUtc;
                    location = (true, key);
                    break;
                }
                case TimelineKind.StepFinished when Value(entry, "step") is { } key:
                {
                    var step = Step(steps, key, key, order: arrived.Count);
                    if (startedAt.Remove(key, out var began)) step.Seconds.Add((entry.AtUtc - began).TotalSeconds);
                    lastFinishedIndex[key] = i;
                    location = (true, key);
                    break;
                }
                case TimelineKind.Question:
                {
                    var key = QuestionKey(entry);
                    var question = Question(questions, key, entry);
                    question.Asked++;
                    pending = (key, entry.AtUtc);
                    location = (false, key);
                    break;
                }
                case TimelineKind.Answer when pending is { } open:
                {
                    var question = questions[open.Key];
                    question.Answered++;
                    question.Answers[entry.Text] = question.Answers.GetValueOrDefault(entry.Text) + 1;
                    question.Seconds.Add((entry.AtUtc - open.At).TotalSeconds);
                    pending = null;
                    location = (false, open.Key);
                    break;
                }
            }
        }

        // "Seguiu" = terminou o passo e ainda houve algo depois que não foi a interrupção.
        foreach (var (key, index) in lastFinishedIndex)
            if (entries.Skip(index + 1).Any(e => e.Kind != TimelineKind.Interrupted))
                steps[key].Continued++;

        if (input.Result is AutomationResult.Abandoned or AutomationResult.CancelledByUser && location is { } stopped)
        {
            if (stopped.IsStep) steps[stopped.Key].StoppedHere++;
            else questions[stopped.Key].StoppedHere++;
        }
    }

    private static string? Value(TimelineEntry entry, string key) =>
        entry.Data is { } data && data.TryGetValue(key, out var value) ? value : null;

    /// <summary>
    /// A identidade da pergunta. Confirmação de uma ação agrupa pela ação (o texto traz o nome da impressora, que varia);
    /// as demais agrupam pelo tipo e pelo texto.
    /// </summary>
    private static string QuestionKey(TimelineEntry entry)
    {
        var type = Value(entry, "type") ?? "unknown";
        return type == "confirm" && Value(entry, "action") is { } action ? $"confirm:{action}" : $"{type}:{entry.Text.Trim()}";
    }

    private static StepAccumulator Step(Dictionary<string, StepAccumulator> steps, string key, string label, int order)
    {
        if (!steps.TryGetValue(key, out var step)) steps[key] = step = new StepAccumulator(key, label, order);
        else step.Order = Math.Min(step.Order, order);
        return step;
    }

    private static QuestionAccumulator Question(Dictionary<string, QuestionAccumulator> questions, string key, TimelineEntry entry)
    {
        if (!questions.TryGetValue(key, out var question))
            questions[key] = question = new QuestionAccumulator(key, Value(entry, "type") ?? "unknown", entry.Text.Trim());
        return question;
    }

    private static Timing TimingOf(List<double> seconds)
    {
        if (seconds.Count < MinSample) return new Timing(seconds.Count, null);
        var sorted = seconds.Order().ToList();
        var middle = sorted.Count / 2;
        return new Timing(sorted.Count, sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2);
    }

    private sealed class StepAccumulator(string key, string label, int order)
    {
        public string Key { get; } = key;
        public string Label { get; } = label;
        public int Order { get; set; } = order;
        public int Arrived { get; set; }
        public int Continued { get; set; }
        public int StoppedHere { get; set; }
        public List<double> Seconds { get; } = [];

        public StepStat ToStat() => new(Key, Label, Arrived, Continued, StoppedHere, TimingOf(Seconds));
    }

    private sealed class QuestionAccumulator(string key, string type, string text)
    {
        public string Key { get; } = key;
        public int Asked { get; set; }
        public int Answered { get; set; }
        public int StoppedHere { get; set; }
        public Dictionary<string, int> Answers { get; } = new(StringComparer.Ordinal);
        public List<double> Seconds { get; } = [];

        public QuestionStat ToStat() => new(
            Key, type, text, Asked, Answered, StoppedHere,
            Answers.OrderByDescending(a => a.Value).ThenBy(a => a.Key, StringComparer.Ordinal)
                .Select(a => new AnswerCount(a.Key, a.Value)).ToList(),
            TimingOf(Seconds));
    }
}
