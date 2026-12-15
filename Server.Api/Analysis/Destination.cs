using System.Text.Json.Serialization;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Api.Analysis;

/// <summary>Para onde o atendimento foi quando a automação terminou com ele.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Destination
{
    ResolvedByAutomation,
    ForwardedToSupport,
    CancelledByUser,
    Abandoned,
    Failed
}

public static class Destinations
{
    /// <summary>
    /// O destino vem só do resultado da automação (a situação de suporte não conta: o painel registra o que a automação fez).
    /// Abandonado e Falhou ficam separados de "encaminhado": a análise precisa distinguir quem desistiu de quem a automação passou adiante.
    /// </summary>
    public static Destination Of(AutomationResult result) => result switch
    {
        AutomationResult.Resolved => Destination.ResolvedByAutomation,
        AutomationResult.NotResolved or AutomationResult.Inconclusive => Destination.ForwardedToSupport,
        AutomationResult.CancelledByUser => Destination.CancelledByUser,
        AutomationResult.Abandoned => Destination.Abandoned,
        AutomationResult.Failed => Destination.Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(result), result, "Resultado desconhecido.")
    };

    /// <summary>Os resultados que levam a este destino (o inverso de <see cref="Of"/>), para filtrar a lista pelo banco.</summary>
    public static AutomationResult[] Results(Destination destination) =>
        Enum.GetValues<AutomationResult>().Where(r => Of(r) == destination).ToArray();
}
