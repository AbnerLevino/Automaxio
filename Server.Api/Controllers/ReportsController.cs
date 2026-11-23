using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Ingestion;
using AutomationPlatform.Server.Api.Realtime;
using AutomationPlatform.Server.Api.Tickets;
using Microsoft.AspNetCore.Mvc;

namespace AutomationPlatform.Server.Api.Controllers;

/// <summary>Por onde as máquinas dos clientes entregam os relatórios. É o único endpoint que exige a chave da instalação.</summary>
[ApiController]
[Route("api/relatorios")]
public sealed class ReportsController(ReportIngestor ingestor, ITicketNotifier notifier) : ControllerBase
{
    /// <summary>Tamanho máximo de um relatório. Um atendimento real fica bem abaixo disso.</summary>
    public const int MaxReportBytes = 1024 * 1024;

    /// <summary>Recebe o relatório de um atendimento. Reenviar o mesmo relatório não cria outro chamado.</summary>
    [HttpPost]
    [RequestSizeLimit(MaxReportBytes)]
    [ProducesResponseType<IngestResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<IngestResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Receive(
        [FromBody] DiagnosticReport report,
        [FromHeader(Name = ClientKeys.Header)] string? installationKey,
        CancellationToken ct)
    {
        // O Kestrel já corta antes de ler (RequestSizeLimit); esta conferência vale para qualquer servidor.
        if (Request.ContentLength > MaxReportBytes)
            return Problem("O relatório passa do tamanho máximo.", statusCode: StatusCodes.Status413PayloadTooLarge, title: "Relatório grande demais");

        var result = await ingestor.IngestAsync(report, installationKey, ct);
        if (result is IngestResult.Created created) await notifier.TicketCreatedAsync(created.TicketNumber, ct);

        return result switch
        {
            IngestResult.Created c => CreatedAtAction(nameof(TicketsController.Get), "Tickets",
                new { number = c.TicketNumber }, new IngestResponse(c.TicketNumber, Duplicate: false)),
            IngestResult.Duplicate d => Ok(new IngestResponse(d.TicketNumber, Duplicate: true)),
            IngestResult.Invalid i => Problem(i.Reason, statusCode: StatusCodes.Status400BadRequest, title: "Relatório inválido"),
            _ => Unauthorized()
        };
    }
}
