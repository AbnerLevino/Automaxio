using AutomationPlatform.Server.Api.Analysis;
using AutomationPlatform.Server.Api.Catalog;
using AutomationPlatform.Server.Api.Data;
using AutomationPlatform.Server.Api.Realtime;
using AutomationPlatform.Server.Api.Tickets;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AutomationPlatform.Server.Api.Controllers;

/// <summary>
/// O que o painel do suporte usa: lista, chamado, resumo e as ações dos técnicos. Cada ação é um POST com o nome
/// do que se faz (assumir, anotar, encerrar, reabrir), para cada transição ter a sua regra.
/// </summary>
[ApiController]
[Route("api/chamados")]
public sealed class TicketsController(
    AppDbContext db, TicketQueries queries, ITicketNotifier notifier, TimeProvider clock) : ControllerBase
{
    /// <summary>A lista de chamados, do mais novo para o mais antigo.</summary>
    [HttpGet]
    public Task<TicketPage> List(
        [FromQuery(Name = "situacao")] SupportStatus? status,
        [FromQuery(Name = "resultado")] AutomationResult? result,
        [FromQuery(Name = "cliente")] string? client,
        [FromQuery(Name = "categoria")] PrinterCategory? category,
        [FromQuery(Name = "de")] DateOnly? from,
        [FromQuery(Name = "ate")] DateOnly? to,
        [FromQuery(Name = "demo")] bool? demo,
        [FromQuery(Name = "busca")] string? search,
        [FromQuery(Name = "pagina")] int page = 1,
        [FromQuery(Name = "tamanho")] int pageSize = 25,
        [FromQuery(Name = "destino")] Destination? destination = null,
        [FromQuery(Name = "causa")] string? cause = null,
        [FromQuery(Name = "parouEm")] string? stoppedAt = null,
        [FromQuery(Name = "pergunta")] string? question = null,
        [FromQuery(Name = "resposta")] string? answer = null,
        CancellationToken ct = default) =>
        queries.ListAsync(new TicketFilter(
            status, result, client, category, from, to, demo, search, page, pageSize, destination, cause, stoppedAt, question, answer), ct);

    /// <summary>
    /// A lista, no mesmo recorte e com os mesmos filtros, em CSV para o Excel (no máximo <see cref="TicketQueries.MaxExportRows"/> linhas).
    /// Sem comentário do usuário nem resumo: texto livre pode ter dado pessoal.
    /// </summary>
    [HttpGet("exportar")]
    [Produces(CsvExport.ContentType)]
    public async Task<FileContentResult> Export(
        [FromQuery(Name = "resultado")] AutomationResult? result,
        [FromQuery(Name = "cliente")] string? client,
        [FromQuery(Name = "categoria")] PrinterCategory? category,
        [FromQuery(Name = "de")] DateOnly? from,
        [FromQuery(Name = "ate")] DateOnly? to,
        [FromQuery(Name = "demo")] bool? demo,
        [FromQuery(Name = "busca")] string? search,
        [FromQuery(Name = "destino")] Destination? destination = null,
        [FromQuery(Name = "causa")] string? cause = null,
        [FromQuery(Name = "parouEm")] string? stoppedAt = null,
        [FromQuery(Name = "pergunta")] string? question = null,
        [FromQuery(Name = "resposta")] string? answer = null,
        CancellationToken ct = default)
    {
        var filter = new TicketFilter(
            null, result, client, category, from, to, demo, search, 1, TicketQueries.MaxExportRows, destination, cause, stoppedAt, question, answer);
        var page = await queries.ListAsync(filter, ct, TicketQueries.MaxExportRows);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.Local).DateTime);
        return File(CsvExport.Build(page.Items), CsvExport.ContentType, $"atendimentos-{today:yyyy-MM-dd}.csv");
    }

    /// <summary>Contadores (real e demonstração separados) e o gráfico por dia. Sem datas: os últimos 14 dias.</summary>
    [HttpGet("resumo")]
    public Task<TicketSummary> Summary(
        [FromQuery(Name = "de")] DateOnly? from, [FromQuery(Name = "ate")] DateOnly? to,
        [FromQuery(Name = "demo")] bool? demo, CancellationToken ct) =>
        queries.SummaryAsync(from, to, demo, ct);

    /// <summary>O chamado completo: relatório, trabalho do suporte e histórico da máquina.</summary>
    [HttpGet("{number:int}")]
    [ProducesResponseType<TicketDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketDetail>> Get(int number, CancellationToken ct) =>
        await queries.GetAsync(number, ct) is { } detail ? detail : NotFound();

    [HttpPost("{number:int}/assumir")]
    [ProducesResponseType<TicketDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<TicketDetail>> Assign(int number, [FromBody] AssignRequest request, CancellationToken ct) =>
        ChangeAsync(number, (t, now) => TicketWorkflow.Assign(t, request.Technician, now), ct);

    [HttpPost("{number:int}/anotacoes")]
    [ProducesResponseType<TicketDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<TicketDetail>> Note(int number, [FromBody] NoteRequest request, CancellationToken ct) =>
        ChangeAsync(number, (t, now) => TicketWorkflow.AddNote(t, request.Technician, request.Text, now), ct);

    [HttpPost("{number:int}/encerrar")]
    [ProducesResponseType<TicketDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<TicketDetail>> Close(int number, [FromBody] CloseRequest request, CancellationToken ct) =>
        ChangeAsync(number, (t, now) => TicketWorkflow.Close(t, request.Technician, request.Note, now), ct);

    [HttpPost("{number:int}/reabrir")]
    [ProducesResponseType<TicketDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<TicketDetail>> Reopen(int number, [FromBody] ReopenRequest request, CancellationToken ct) =>
        ChangeAsync(number, (t, now) => TicketWorkflow.Reopen(t, request.Technician, now), ct);

    /// <summary>Carrega, aplica a regra, grava, avisa os painéis abertos e devolve o chamado atualizado.</summary>
    private async Task<ActionResult<TicketDetail>> ChangeAsync(
        int number, Func<Ticket, DateTime, TicketWorkflow.Outcome> change, CancellationToken ct)
    {
        var ticket = await db.Tickets.Include(t => t.Events).FirstOrDefaultAsync(t => t.Id == number, ct);
        if (ticket is null) return NotFound();

        var outcome = change(ticket, clock.GetUtcNow().UtcDateTime);
        if (!outcome.Ok)
            return Problem(outcome.Problem,
                statusCode: outcome.IsConflict ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest,
                title: outcome.IsConflict ? "Ação não permitida agora" : "Dados incompletos");

        await db.SaveChangesAsync(ct);
        await notifier.TicketUpdatedAsync(number, ct);
        return (await queries.GetAsync(number, ct))!;
    }
}
