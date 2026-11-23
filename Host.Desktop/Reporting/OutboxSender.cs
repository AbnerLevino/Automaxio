using System.Net.Http;
using System.Net;
using System.Text;
using AutomationPlatform.Contracts;

namespace AutomationPlatform.Host.Desktop.Reporting;

public enum UploadOutcome
{
    /// <summary>O servidor guardou (ou já tinha guardado: reenvio).</summary>
    Delivered,
    /// <summary>Sem conexão, servidor fora, chave recusada: tenta de novo depois, sem perder nada.</summary>
    RetryLater,
    /// <summary>O servidor recusou o relatório em si (formato inválido, grande demais): não adianta reenviar.</summary>
    Rejected
}

/// <summary>Envia UM relatório ao servidor do painel. Não decide nada sobre a caixa de saída.</summary>
public sealed class ReportUploader(HttpClient http, ReportingConfig config)
{
    public const string KeyHeader = "X-Installation-Key";

    public async Task<UploadOutcome> UploadAsync(DiagnosticReport report, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(config.Server, "api/relatorios"))
        {
            Content = new StringContent(ReportSerializer.Serialize(report), Encoding.UTF8, "application/json")
        };
        request.Headers.Add(KeyHeader, config.InstallationKey);

        try
        {
            using var response = await http.SendAsync(request, ct);
            return response.StatusCode switch
            {
                HttpStatusCode.Created or HttpStatusCode.OK => UploadOutcome.Delivered,
                HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnprocessableEntity => UploadOutcome.Rejected,
                _ => UploadOutcome.RetryLater   // 401 (chave errada: dá para corrigir a configuração), 5xx...
            };
        }
        catch (HttpRequestException) { return UploadOutcome.RetryLater; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return UploadOutcome.RetryLater; }   // tempo limite
    }
}

/// <summary>
/// Esvazia a caixa de saída: ao abrir o programa, logo depois de cada atendimento e de tempos em tempos.
/// Um envio por vez; quem pede durante um envio espera ele acabar e confere a caixa de novo.
/// </summary>
public sealed class OutboxSender(ReportOutbox outbox, ReportUploader uploader, TimeSpan staleDraftsAfter)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Avisado quando um relatório chega ao servidor (para a tela dizer "foram enviados").</summary>
    public event Action<Guid>? Delivered;

    public async Task SendPendingAsync(CancellationToken ct)
    {
        // Um envio por vez. Quem chega durante um envio ESPERA a vez e depois confere a caixa de novo: assim, quando
        // esta chamada termina, tudo o que estava na caixa no momento do pedido já foi tentado (a janela confia
        // nisso antes de fechar o programa).
        await _gate.WaitAsync(ct);
        try
        {
            outbox.PromoteStaleDrafts(staleDraftsAfter);
            foreach (var pending in outbox.Pending())
            {
                ct.ThrowIfCancellationRequested();
                if (!await SendOneAsync(pending, ct)) break;   // sem conexão: o resto também não vai
            }
        }
        finally { _gate.Release(); }
    }

    /// <summary>Envia tudo ao começar e depois a cada <paramref name="every"/>, até <paramref name="ct"/> cancelar.</summary>
    public async Task RunPeriodicallyAsync(TimeSpan every, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(every);
        try
        {
            do { await SafeSendAsync(ct); }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { /* o programa está fechando */ }
    }

    /// <summary>Para chamadas "dispare e esqueça": qualquer erro inesperado fica aqui, a tela nunca é afetada.</summary>
    public async Task SafeSendAsync(CancellationToken ct)
    {
        try { await SendPendingAsync(ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { /* o próximo ciclo tenta de novo */ }
    }

    /// <returns>false = o servidor não está alcançável agora.</returns>
    private async Task<bool> SendOneAsync(PendingReport pending, CancellationToken ct)
    {
        DiagnosticReport report;
        try { report = outbox.Read(pending); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            outbox.Reject(pending);   // arquivo corrompido: não adianta tentar
            return true;
        }

        switch (await uploader.UploadAsync(report, ct))
        {
            case UploadOutcome.Delivered:
                outbox.MarkDelivered(pending);
                Delivered?.Invoke(pending.ReportId);
                return true;
            case UploadOutcome.Rejected:
                outbox.Reject(pending);
                return true;
            default:
                return false;
        }
    }
}

/// <summary>
/// O destino do relatório quando o envio está configurado: carimba a origem (cliente e máquina), coloca na caixa de
/// saída e dispara o envio sem esperar. O atendimento encerra na hora; o envio corre por fora.
/// </summary>
public sealed class OutboxReportSink(ReportOutbox outbox, OutboxSender sender, ReportOrigin origin) : IReportSink
{
    public OutboxSender Sender => sender;

    public DiagnosticReport Stamp(DiagnosticReport report) => report with { Origin = origin };

    public Task SubmitAsync(DiagnosticReport report, CancellationToken cancellationToken)
    {
        outbox.Enqueue(Stamp(report));
        _ = sender.SafeSendAsync(CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>O rascunho do atendimento em andamento (chamado a cada passo).</summary>
    public void SaveDraft(DiagnosticReport partial) => outbox.SaveDraft(Stamp(partial));
}
