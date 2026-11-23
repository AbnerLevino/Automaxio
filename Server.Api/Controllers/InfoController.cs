using AutomationPlatform.Server.Api.Tickets;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace AutomationPlatform.Server.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class InfoController(TicketQueries queries, IOptions<PainelOptions> options) : ControllerBase
{
    /// <summary>Os clientes cadastrados (para o filtro da lista).</summary>
    [HttpGet("clientes")]
    public Task<IReadOnlyList<ClientDto>> Clients(CancellationToken ct) => queries.ClientsAsync(ct);

    /// <summary>Como o servidor está rodando: o painel mostra um aviso se estiver aberto na rede.</summary>
    [HttpGet("ambiente")]
    public EnvironmentInfo Environment() => new(
        typeof(InfoController).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
        options.Value.ListenOnNetwork,
        options.Value is { ListenOnNetwork: true, AllowHttpOnNetwork: true },
        options.Value.RepeatWindowDays);
}
