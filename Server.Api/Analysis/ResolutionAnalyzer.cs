using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Catalog;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Api.Analysis;

/// <summary>Uma causa encontrada e o que aconteceu com os atendimentos dela.</summary>
/// <param name="WithoutCorrection">Atendimentos desta causa em que nenhuma correção foi tentada (a página de teste não conta): o fluxo ainda não sabe corrigir.</param>
public sealed record CauseStat(string Code, string Title, int Attendances, int Resolved, int Forwarded, int WithoutCorrection);

/// <summary>Uma correção tentada e como terminou, em contagem de tentativas.</summary>
public sealed record ActionStat(
    string ActionId, string DisplayName, int Tried, int Confirmed, int Resolved, int NotResolved, int Inconclusive,
    int ExecutionFailed, int ElevationDenied, int PreconditionFailed, int NotConfirmed);

public sealed record CategoryStat(PrinterCategory? Category, int Attendances, int Resolved);
public sealed record ModelStat(string Brand, string Model, PrinterCategory? Category, int Attendances, int Resolved);
public sealed record DriverCount(DriverStatus Status, int Attendances, int Resolved);

/// <param name="Repeating">Atendimentos de uma impressora que já tinha tido outro atendimento na mesma máquina no período de reincidência.</param>
public sealed record Equipment(
    IReadOnlyList<CategoryStat> Categories, IReadOnlyList<ModelStat> Models, IReadOnlyList<DriverCount> Drivers, int Repeating);

/// <param name="WithoutCause">Atendimentos em que o fluxo não achou causa: o que ele ainda não sabe diagnosticar.</param>
public sealed record Resolution(
    int Total, int WithoutCause, IReadOnlyList<CauseStat> Causes, IReadOnlyList<ActionStat> Actions, Equipment Equipment);

/// <summary>O que a automação resolve e o que não resolve: por causa, por correção tentada e por equipamento.</summary>
public static class ResolutionAnalyzer
{
    /// <summary>A página de teste é só conferência: não é uma correção. É o mesmo id de <c>PrinterActionIds.PrintTestPage</c> (o servidor só conhece os contratos).</summary>
    private const string TestPageActionId = "printing.testpage.print";

    public static Resolution Analyze(IReadOnlyList<JourneyInput> inputs)
    {
        var withCause = inputs.Where(i => i.Facts?.CauseCode is not null).ToList();

        var causes = withCause.GroupBy(i => i.Facts!.CauseCode!)
            .Select(g => new CauseStat(
                g.Key, CauseNames.For(g.Key) ?? g.Select(i => i.Facts!.CauseTitle).FirstOrDefault(t => t is not null) ?? g.Key, g.Count(),
                g.Count(i => IsResolved(i)), g.Count(i => Destinations.Of(i.Result) == Destination.ForwardedToSupport),
                g.Count(i => !i.Report.Actions.Any(a => a.ActionId != TestPageActionId))))
            .OrderByDescending(c => c.Forwarded).ThenByDescending(c => c.Attendances).ThenBy(c => c.Code, StringComparer.Ordinal)
            .ToList();

        var actions = inputs.SelectMany(i => i.Report.Actions).GroupBy(a => a.ActionId)
            .Select(g => new ActionStat(
                g.Key, g.First().DisplayName, g.Count(), g.Count(a => a.Confirmed),
                g.Count(a => a.Status == ActionStatus.Resolved), g.Count(a => a.Status == ActionStatus.NotResolved),
                g.Count(a => a.Status == ActionStatus.Inconclusive), g.Count(a => a.Status == ActionStatus.ExecutionFailed),
                g.Count(a => a.Status == ActionStatus.ElevationDenied), g.Count(a => a.Status == ActionStatus.PreconditionFailed),
                g.Count(a => a.Status == ActionStatus.NotConfirmed)))
            .OrderByDescending(a => a.Tried).ThenBy(a => a.ActionId, StringComparer.Ordinal).ToList();

        var known = inputs.Where(i => i.Facts is not null).ToList();
        var categories = known.GroupBy(i => i.Facts!.Category)
            .Select(g => new CategoryStat(g.Key, g.Count(), g.Count(IsResolved)))
            .OrderByDescending(c => c.Attendances).ToList();
        var models = known.Where(i => i.Facts!.Model is not null).GroupBy(i => (i.Facts!.Brand ?? "", i.Facts!.Model!))
            .Select(g => new ModelStat(g.Key.Item1, g.Key.Item2, g.First().Facts!.Category, g.Count(), g.Count(IsResolved)))
            .OrderByDescending(m => m.Attendances).ThenBy(m => m.Model, StringComparer.Ordinal).ToList();
        var drivers = known.GroupBy(i => i.Facts!.DriverStatus)
            .Select(g => new DriverCount(g.Key, g.Count(), g.Count(IsResolved)))
            .OrderBy(d => d.Status).ToList();

        return new Resolution(
            inputs.Count, inputs.Count - withCause.Count, causes, actions,
            new Equipment(categories, models, drivers, known.Count(i => i.Facts!.RepeatCount > 0)));
    }

    private static bool IsResolved(JourneyInput input) => Destinations.Of(input.Result) == Destination.ResolvedByAutomation;
}
