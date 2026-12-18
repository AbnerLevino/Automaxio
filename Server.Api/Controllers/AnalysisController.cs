using AutomationPlatform.Server.Api.Analysis;
using AutomationPlatform.Server.Api.Tickets;
using Microsoft.AspNetCore.Mvc;

namespace AutomationPlatform.Server.Api.Controllers;

/// <summary>
/// A análise da automação: três leituras, só GET, sobre os atendimentos do período (sem datas, todos). Cada uma lê os
/// relatórios guardados e entrega ao analisador, que só calcula. Real e demonstração se escolhem por <c>demo</c>.
/// </summary>
[ApiController]
[Route("api/analise")]
public sealed class AnalysisController(TicketQueries queries) : ControllerBase
{
    /// <summary>A primeira tela: para onde os atendimentos foram, como as pessoas reagiram e o que merece atenção.</summary>
    [HttpGet("visao-geral")]
    public async Task<Overview> GetOverview(
        [FromQuery(Name = "de")] DateOnly? from, [FromQuery(Name = "ate")] DateOnly? to, [FromQuery(Name = "demo")] bool? demo,
        CancellationToken ct)
    {
        var inputs = await queries.InputsAsync(from, to, demo, ct);
        var attention = AttentionRules.Build(inputs, JourneyAnalyzer.Analyze(inputs), ResolutionAnalyzer.Analyze(inputs));
        var overview = OverviewAnalyzer.Analyze(inputs, attention);

        // Contra o quê comparar: o período de mesmo tamanho logo antes. Só há quando o recorte tem as duas datas.
        if (PeriodMath.Previous(from, to) is not { } before) return overview;
        var (total, resolved) = await queries.CountAsync(before.From, before.To, demo, ct);
        return overview with { Previous = new PreviousPeriod(before.From, before.To, total, resolved) };
    }

    /// <summary>Onde as pessoas travam: cada passo e cada pergunta do fluxo, com quem chegou, seguiu e parou.</summary>
    [HttpGet("jornada")]
    public async Task<JourneyAnalysis> GetJourney(
        [FromQuery(Name = "de")] DateOnly? from, [FromQuery(Name = "ate")] DateOnly? to, [FromQuery(Name = "demo")] bool? demo,
        CancellationToken ct) =>
        JourneyAnalyzer.Analyze(await queries.InputsAsync(from, to, demo, ct));

    /// <summary>
    /// O compartilhamento de impressora: quantos atendimentos conectaram (de primeira, com o comando do erro, só com o pacote) e,
    /// por erro, qual passo foi aplicado e se a conexão veio depois. É o que o "cérebro" vai estudar.
    /// </summary>
    [HttpGet("compartilhamento")]
    public async Task<SharingOverview> GetSharing(
        [FromQuery(Name = "de")] DateOnly? from, [FromQuery(Name = "ate")] DateOnly? to, [FromQuery(Name = "demo")] bool? demo,
        CancellationToken ct) =>
        SharingAnalyzer.Analyze(await queries.InputsAsync(from, to, demo, ct));

    /// <summary>O que a automação resolve e o que não resolve: por causa, por correção e por equipamento.</summary>
    [HttpGet("resolucao")]
    public async Task<Resolution> GetResolution(
        [FromQuery(Name = "de")] DateOnly? from, [FromQuery(Name = "ate")] DateOnly? to, [FromQuery(Name = "demo")] bool? demo,
        CancellationToken ct) =>
        ResolutionAnalyzer.Analyze(await queries.InputsAsync(from, to, demo, ct));
}
