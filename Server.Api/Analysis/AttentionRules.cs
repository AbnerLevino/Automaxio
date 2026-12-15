using AutomationPlatform.Server.Api.Catalog;

namespace AutomationPlatform.Server.Api.Analysis;

/// <summary>
/// As frases de "merece atenção" da Visão geral. Cada uma nasce de uma regra sobre os números (nunca de texto livre) e
/// só aponta o que os dados mostram: não diz o motivo. Os limites são do desenho (docs/superpowers/specs/2026-12-15-painel-de-analise-design.md).
/// </summary>
public static class AttentionRules
{
    /// <summary>Uma causa com tantos atendimentos e nenhum resolvido, ou um passo onde tantos pararam, merece uma frase.</summary>
    public const int MinCases = 3;
    /// <summary>Quantos atendimentos de equipamentos que voltam, ou de driver diferente do homologado, bastam para a frase.</summary>
    public const int MinRepeats = 2;
    /// <summary>A mediana de uma pergunta precisa passar tantas vezes a das outras do mesmo tipo.</summary>
    public const double SlowFactor = 3;
    public const int MaxSentences = 5;

    public static IReadOnlyList<Attention> Build(
        IReadOnlyList<JourneyInput> inputs, JourneyAnalysis journey, Resolution resolution)
    {
        var found = new List<Attention>();

        foreach (var cause in resolution.Causes.Where(c => c.Attendances >= MinCases && c.Resolved == 0))
            found.Add(new Attention("cause-never-resolved",
                $"A causa “{cause.Title}” apareceu em {cause.Attendances} atendimentos e a automação não resolveu nenhum.",
                $"causa={Uri.EscapeDataString(cause.Code)}"));

        foreach (var step in journey.Steps.Where(s => s.StoppedHere >= MinCases).OrderByDescending(s => s.StoppedHere))
            found.Add(new Attention("stopped-at-step",
                $"{step.StoppedHere} atendimentos pararam em “{step.Label}”.", $"parouEm={Uri.EscapeDataString(step.Key)}"));
        foreach (var question in journey.Questions.Where(q => q.StoppedHere >= MinCases).OrderByDescending(q => q.StoppedHere))
            found.Add(new Attention("stopped-at-question",
                $"{question.StoppedHere} atendimentos pararam na pergunta “{question.Text}”.", $"parouEm={Uri.EscapeDataString(question.Key)}"));

        foreach (var group in journey.Questions.Where(q => q.ResponseTime.MedianSeconds is not null).GroupBy(q => q.Type).Where(g => g.Count() >= 2))
            foreach (var question in group)
            {
                var others = group.Where(q => q != question).Select(q => q.ResponseTime.MedianSeconds!.Value).Order().ToList();
                var reference = others[others.Count / 2];
                if (reference > 0 && question.ResponseTime.MedianSeconds >= reference * SlowFactor)
                    found.Add(new Attention("slow-question",
                        $"Na pergunta “{question.Text}” a mediana até a resposta foi de {Seconds(question.ResponseTime.MedianSeconds!.Value)}, "
                        + $"bem acima das outras do mesmo tipo ({Seconds(reference)}).",
                        $"pergunta={Uri.EscapeDataString(question.Key)}"));
            }

        var repeating = resolution.Equipment.Repeating;
        if (repeating >= MinRepeats)
            found.Add(new Attention("repeating-equipment",
                $"{repeating} atendimentos são de impressoras que já tinham tido outro atendimento recente na mesma máquina.", null));

        var driverMismatch = inputs.Count(i => i.Facts is { DriverStatus: DriverStatus.Older or DriverStatus.Different }
            && Destinations.Of(i.Result) != Destination.ResolvedByAutomation);
        if (driverMismatch >= MinRepeats)
            found.Add(new Attention("driver-differs",
                $"{driverMismatch} atendimentos não resolvidos tinham o driver diferente do homologado (uma associação nos dados, não prova de causa).", null));

        return found.Take(MaxSentences).ToList();
    }

    private static string Seconds(double seconds) =>
        seconds >= 60 ? $"{(int)(seconds / 60)}min {(int)(seconds % 60)}s" : $"{(int)Math.Round(seconds)}s";
}
