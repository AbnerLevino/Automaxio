using System.Threading.Channels;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Sharing;
using AutomationPlatform.Host.Desktop.Chat;

namespace AutomationPlatform.Host.Desktop.Guided;

/// <summary>
/// Liga o fluxo guiado à tela. Roda o fluxo em segundo plano e consome, NA ORDEM, tudo que ele produz
/// (eventos e perguntas) numa fila só, mostrando cada coisa pelo <see cref="IGuidedScreen"/> no ritmo da conversa.
/// No fim mostra a conclusão. Se a tela falhar ou for cancelada, o fluxo é cancelado junto.
/// <para>Inatividade: se uma pergunta fica sem resposta por <paramref name="inactivityLimit"/> (15 minutos por padrão),
/// o atendimento é encerrado como abandonado e o relatório parcial é entregue mesmo assim.</para>
/// </summary>
public sealed class GuidedPresenter(ChatPacing pacing, IReportSink sink, TimeSpan? inactivityLimit = null, TimeProvider? clock = null)
{
    public static readonly TimeSpan DefaultInactivityLimit = TimeSpan.FromMinutes(15);

    private readonly TimeSpan _limit = inactivityLimit ?? DefaultInactivityLimit;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>
    /// Recebe, depois de cada passo mostrado, o relatório parcial do atendimento (como ficaria se parasse agora).
    /// A janela usa para salvar um rascunho: se o computador desligar no meio, o atendimento não se perde.
    /// </summary>
    public Action<DiagnosticReport>? Drafts { get; init; }

    /// <summary>O motivo registrado quando o atendimento é encerrado por falta de resposta.</summary>
    public string InactivityReason =>
        $"O atendimento ficou {Minutes(_limit)} sem resposta e foi encerrado. Nada mais foi alterado.";

    /// <summary>O motivo registrado quando a pessoa sai do atendimento pelo "‹ Ajudas" antes de ele terminar.</summary>
    public const string LeftReason = "A pessoa voltou para a escolha da ajuda antes de o atendimento terminar. Nada mais foi alterado.";

    /// <param name="leave">
    /// A pessoa saiu pelo "‹ Ajudas": o fluxo para (nada mais é alterado) e o relatório vai como abandonado, com
    /// <see cref="LeftReason"/>. Se o fluxo já tinha terminado (só faltava a avaliação), vai o relatório de verdade, sem avaliação.
    /// Diferente de <paramref name="cancellationToken"/> (a janela fechando de vez), que não entrega nada.
    /// </param>
    public async Task<DiagnosticReport> RunAsync(
        Func<IUserInteraction, IGuidedFlow> createFlow, IGuidedScreen screen, CancellationToken cancellationToken,
        CancellationToken leave = default)
    {
        var queue = Channel.CreateUnbounded<ScreenItem>(new UnboundedChannelOptions { SingleReader = true });
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, leave);
        var submitted = false;
        var flow = createFlow(new WindowInteraction(queue.Writer));
        screen.SetProtocol(ReportToChat.Protocol(flow.ReportId));

        var running = Task.Run(async () =>
        {
            try { return await flow.RunAsync(new QueueProgress(queue.Writer), linked.Token); }
            finally { queue.Writer.TryComplete(); }
        }, CancellationToken.None);
        // No instante do "‹ Ajudas": o fluxo já tinha terminado sozinho? (Parado, ele também termina, mas com um relatório
        // "cancelado" sem fechamento, que não é o que aconteceu.)
        var finishedBeforeLeave = false;
        using var leaving = leave.Register(() => finishedBeforeLeave = running.IsCompletedSuccessfully);

        try
        {
            var board = new GuidedBoard();
            await foreach (var item in queue.Reader.ReadAllAsync(linked.Token))
            {
                await ShowAsync(item, board, screen, linked.Token);
                Drafts?.Invoke(flow.AbandonedReport(InactivityReason));
            }

            var report = await running;
            await screen.ShowConclusionAsync(ReportToChat.GuidedConclusion(report), linked.Token);
            return await EndServiceAsync(report, screen, linked.Token, () => submitted = true);
        }
        catch (OperationCanceledException) when (leave.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // Saiu pelo "‹ Ajudas": o fluxo para e o que aconteceu até aqui vai para o suporte, sem tela de conclusão.
            // Só vale o relatório do fluxo se ele já tinha terminado ANTES do clique (faltava só a avaliação); parado no meio,
            // ele devolve um relatório "cancelado" sem fechamento, e o que vai é o de abandono.
            await linked.CancelAsync();
            var finished = finishedBeforeLeave ? await running : null;
            try { await running; } catch { /* o fluxo só estava esperando a resposta */ }
            if (submitted && finished is not null) return finished;

            var report = finished ?? flow.AbandonedReport(LeftReason);
            await sink.SubmitAsync(report, cancellationToken);
            return report;
        }
        catch (InactivityException)
        {
            // Ninguém respondeu: o fluxo para (nada mais é alterado) e o que aconteceu até aqui vai para o suporte.
            await linked.CancelAsync();
            try { await running; } catch { /* o fluxo só estava esperando a resposta */ }

            var abandoned = flow.AbandonedReport(InactivityReason);
            await screen.ShowConclusionAsync(ReportToChat.GuidedConclusion(abandoned), cancellationToken);
            await sink.SubmitAsync(abandoned, cancellationToken);
            await screen.ShowClosedAsync(cancellationToken);
            return abandoned;
        }
        catch
        {
            // A tela falhou ou foi cancelada: solta o fluxo (que pode estar esperando uma resposta) e espera ele terminar.
            await linked.CancelAsync();
            try { await running; } catch { /* o erro que importa é o da tela */ }
            throw;
        }
    }

    /// <summary>
    /// O fim do atendimento: pede a avaliação (a não ser que o usuário tenha cancelado ou a execução tenha falhado,
    /// casos em que não há o que avaliar), entrega o relatório ao destino e mostra que terminou.
    /// </summary>
    private async Task<DiagnosticReport> EndServiceAsync(DiagnosticReport report, IGuidedScreen screen, CancellationToken ct, Action submitted)
    {
        var worthRating = report.ExecutionStatus == ExecutionStatus.Completed && report.Closing is { Result: not FlowResult.Cancelled };
        if (worthRating)
        {
            // Avaliar é opcional: quem some na tela de avaliação não transforma o atendimento em abandonado.
            ServiceFeedback feedback;
            try { feedback = await AwaitUserAsync(screen.CollectFeedbackAsync, ct); }
            catch (InactivityException) { feedback = ServiceFeedback.Create(null, null); }

            if (!feedback.IsEmpty)
                report = report with
                {
                    Feedback = feedback,
                    Timeline = [.. report.Timeline, new TimelineEntry(_clock.GetUtcNow(), TimelineKind.Feedback, Describe(feedback),
                        feedback.Rating is { } r ? new Dictionary<string, string> { ["rating"] = r.ToString() } : null)]
                };
        }

        await sink.SubmitAsync(report, ct);
        submitted();
        await screen.ShowClosedAsync(ct);
        return report;
    }

    private async Task ShowAsync(ScreenItem item, GuidedBoard board, IGuidedScreen screen, CancellationToken ct)
    {
        switch (item)
        {
            case EventItem { Event: var e }:
                if (board.Apply(e))
                {
                    screen.ShowBoard(board);
                    if (e is StepFinished or PrinterStateChanged && pacing.AfterStep > TimeSpan.Zero)
                        await Task.Delay(pacing.AfterStep, ct);
                }
                if (GuidedSpeech.For(e) is { } speech)
                    await screen.SpeakAsync(speech, ct);
                // O comando que acabou de ser dado (com o "Ver mais") e os cartões que só a tela vê (endereço, senha).
                if (e is StepExplained step) await screen.ShowExplanationAsync(step, ct);
                else if (e is InfoCard card) await screen.ShowInfoCardAsync(card, ct);
                break;

            case TextItem t:
                Complete(t.Reply, await AwaitUserAsync(c => screen.AskTextAsync(t.Prompt, c), ct));
                break;

            case ConfirmItem c:
                Complete(c.Reply, await AwaitUserAsync(t => screen.ConfirmAsync(c.Prompt, t), ct));
                break;
            case ChooseItem c:
                Complete(c.Reply, await AwaitUserAsync(t => screen.ChooseAsync(c.Question, c.Options, t), ct));
                break;
            case ChooseManyItem m:
                Complete(m.Reply, await AwaitUserAsync(t => screen.ChooseManyAsync(m.Question, m.Options, t), ct));
                break;
            case PhysicalItem p:
                Complete(p.Reply, await AwaitUserAsync(t => screen.RequestPhysicalAsync(p.Instruction, t), ct));
                break;
            case ResolvedItem r:
                Complete(r.Reply, await AwaitUserAsync(t => screen.AskResolvedAsync(r.Question, t), ct));
                break;
            case PrinterCardItem p:
                Complete(p.Reply, await AwaitUserAsync(t => screen.ReviewInstalledPrinterAsync(p.Card, t), ct));
                break;
        }
    }

    private static void Complete<T>(TaskCompletionSource<T> reply, T answer) => reply.TrySetResult(answer);

    /// <summary>
    /// Espera a resposta do usuário, mas não para sempre: passado o limite, a pergunta é retirada da tela
    /// (o token dela é cancelado) e sai <see cref="InactivityException"/>. Só conta o tempo em que a tela espera o usuário.
    /// </summary>
    private async Task<T> AwaitUserAsync<T>(Func<CancellationToken, Task<T>> ask, CancellationToken ct)
    {
        using var prompt = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var answer = ask(prompt.Token);
        var timeout = Task.Delay(_limit, _clock, prompt.Token);

        var first = await Task.WhenAny(answer, timeout);
        if (first == timeout && timeout.IsCompletedSuccessfully)
        {
            await prompt.CancelAsync();
            throw new InactivityException();
        }

        await prompt.CancelAsync();   // a resposta chegou: o relógio para
        return await answer;
    }

    private static string Describe(ServiceFeedback feedback)
    {
        var parts = new List<string>();
        if (feedback.Rating is { } rating) parts.Add($"Nota {rating} de 5");
        if (feedback.Comment is { } comment) parts.Add($"\"{comment}\"");
        return "Avaliação do usuário: " + string.Join(", ", parts);
    }

    private static string Minutes(TimeSpan limit) =>
        limit.TotalMinutes >= 1
            ? (limit.TotalMinutes == 1 ? "1 minuto" : $"{limit.TotalMinutes:0} minutos")
            : $"{limit.TotalSeconds:0.#} segundos";

    /// <summary>O usuário não respondeu a tempo.</summary>
    private sealed class InactivityException : Exception;

    /// <summary>Entrega os eventos do fluxo à fila, um a um e na ordem (Progress&lt;T&gt; poderia embaralhar).</summary>
    private sealed class QueueProgress(ChannelWriter<ScreenItem> queue) : IProgress<GuidedEvent>
    {
        public void Report(GuidedEvent value) => queue.TryWrite(new EventItem(value));
    }
}
