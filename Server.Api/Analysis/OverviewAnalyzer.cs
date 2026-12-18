using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Api.Analysis;

public sealed record DestinationCount(Destination Destination, int Count);

public sealed record RatingCount(int Rating, int Count);

/// <summary>Um comentário que o usuário deixou ao encerrar, com o atendimento de onde veio (o painel liga um ao outro).</summary>
public sealed record CommentItem(int Number, int? Rating, string Text, DateTimeOffset AtUtc);

/// <summary>
/// Como as pessoas reagiram ao que a automação fez. Avaliar e comentar são opcionais: <see cref="Rated"/> e
/// <see cref="Commented"/> dizem quantos do total o fizeram, e nenhuma média é calculada.
/// </summary>
public sealed record Reaction(int Rated, IReadOnlyList<RatingCount> Ratings, int Commented, IReadOnlyList<CommentItem> Comments);

/// <summary>Dos atendimentos resolvidos pela automação, em que a conclusão se apoia.</summary>
public sealed record ConclusionBasis(int ByUserAnswer, int ByObjectiveReading, int NotApplicable);

/// <summary>Uma frase de "merece atenção", gerada por regra. <see cref="Query"/> é o filtro de Atendimentos que mostra os casos.</summary>
public sealed record Attention(string Code, string Text, string? Query);

/// <param name="Previous">O período anterior de mesmo tamanho; nulo quando o recorte não tem as duas datas.</param>
public sealed record Overview(
    int Total, IReadOnlyList<DestinationCount> Destinations, Reaction Reaction, ConclusionBasis Basis, IReadOnlyList<Attention> Attention,
    PreviousPeriod? Previous = null);

/// <summary>A primeira tela: o que a automação fez, para onde os atendimentos foram e como as pessoas reagiram.</summary>
public static class OverviewAnalyzer
{
    public const int RecentComments = 5;

    public static Overview Analyze(IReadOnlyList<JourneyInput> inputs, IReadOnlyList<Attention> attention)
    {
        var destinations = Enum.GetValues<Destination>()
            .Select(d => new DestinationCount(d, inputs.Count(i => Destinations.Of(i.Result) == d))).ToList();

        var rated = inputs.Where(i => i.Report.Feedback?.Rating is not null).ToList();
        var ratings = Enumerable.Range(1, 5)
            .Select(n => new RatingCount(n, rated.Count(i => i.Report.Feedback!.Rating == n))).ToList();
        var comments = inputs
            .Where(i => !string.IsNullOrWhiteSpace(i.Report.Feedback?.Comment))
            .OrderByDescending(i => i.Report.StartedAtUtc)
            .Select(i => new CommentItem(i.Number, i.Report.Feedback!.Rating, i.Report.Feedback.Comment!, i.Report.StartedAtUtc))
            .ToList();

        var resolved = inputs.Where(i => i.Result == AutomationResult.Resolved).ToList();
        var basis = new ConclusionBasis(
            resolved.Count(i => i.Report.Closing?.Basis == ClosingBasis.UserAnswer),
            resolved.Count(i => i.Report.Closing?.Basis == ClosingBasis.ObjectiveVerification),
            resolved.Count(i => i.Report.Closing?.Basis is null or ClosingBasis.None));

        return new Overview(
            inputs.Count, destinations,
            new Reaction(rated.Count, ratings, comments.Count, comments.Take(RecentComments).ToList()),
            basis, attention);
    }
}
