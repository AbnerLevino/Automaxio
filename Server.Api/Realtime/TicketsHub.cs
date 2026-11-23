using Microsoft.AspNetCore.SignalR;

namespace AutomationPlatform.Server.Api.Realtime;

/// <summary>
/// O canal em tempo real do painel (SignalR: uma conexão aberta com o navegador, por WebSocket quando dá).
/// O painel só escuta; quem fala é o servidor, quando um chamado chega ou muda.
/// </summary>
public sealed class TicketsHub : Hub
{
    public const string Path = "/hubs/chamados";
    public const string TicketCreated = "ChamadoCriado";
    public const string TicketUpdated = "ChamadoAtualizado";
}

/// <summary>Avisa os painéis abertos. Uma interface pequena, para os testes não precisarem de SignalR.</summary>
public interface ITicketNotifier
{
    Task TicketCreatedAsync(int number, CancellationToken ct);
    Task TicketUpdatedAsync(int number, CancellationToken ct);
}

public sealed class SignalRTicketNotifier(IHubContext<TicketsHub> hub, ILogger<SignalRTicketNotifier> log) : ITicketNotifier
{
    public Task TicketCreatedAsync(int number, CancellationToken ct) => SendAsync(TicketsHub.TicketCreated, number, ct);
    public Task TicketUpdatedAsync(int number, CancellationToken ct) => SendAsync(TicketsHub.TicketUpdated, number, ct);

    // O aviso é um extra: se falhar, o chamado já está gravado e o painel vê na próxima atualização.
    private async Task SendAsync(string message, int number, CancellationToken ct)
    {
        try { await hub.Clients.All.SendAsync(message, number, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Não consegui avisar os painéis sobre o chamado {Number}.", number); }
    }
}
