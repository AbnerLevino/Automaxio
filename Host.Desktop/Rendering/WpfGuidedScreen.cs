using System.Windows;
using System.Windows.Controls;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Host.Desktop.Chat;
using AutomationPlatform.Host.Desktop.Composition;
using AutomationPlatform.Host.Desktop.Guided;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>
/// O que a janela empresta ao fluxo do "Impressora não imprime" para ele ser um quadro de verificação: o quadro em si e os
/// lugares onde a janela mostra o subtítulo, o protocolo e a conversa do fim.
/// </summary>
/// <param name="View">O quadro de duas colunas.</param>
/// <param name="SetSubtitle">Escreve a linha do cabeçalho ("Impressora não imprime · X").</param>
/// <param name="SetProtocol">Escreve o protocolo à direita do cabeçalho.</param>
/// <param name="ShowConversation">Abre a conversa embaixo do quadro (conclusão, avaliação, "encerrado"): a única conversa do fim.</param>
public sealed record VerificationFrame(
    VerificationView View, Action<string> SetSubtitle, Action<string> SetProtocol, Action ShowConversation);

/// <summary>
/// A tela real do fluxo guiado. Nos fluxos do compartilhamento, traduz cada pedido do apresentador em bolhas, cartões e botões do
/// <see cref="ChatView"/>. No "Impressora não imprime" (quando a janela passa um <see cref="VerificationFrame"/>), a conversa
/// só aparece no fim: as verificações e as causas vão para o quadro e as perguntas viram botões dentro dos cartões.
/// Só desenha; as regras ficam em <see cref="GuidedPresenter"/>.
/// </summary>
public sealed class WpfGuidedScreen(ChatView view, VerificationFrame? frame = null) : IGuidedScreen
{
    private string? _previousSpeech;
    private bool _conversationOpen;

    /// <summary>No quadro de verificação e ainda antes do fim: as perguntas vão para os cartões, e as falas não viram bolhas.</summary>
    private bool OnBoard => frame is not null && !_conversationOpen;

    public async Task SpeakAsync(string text, CancellationToken cancellationToken)
    {
        // O quadro já mostra tudo o que a narração diria; a conversa só volta no fim ("Atendimento encerrado").
        if (OnBoard) return;

        // Tempo para ler a fala anterior; só então a próxima começa a ser digitada.
        await view.WaitAsync(view.Pacing.Reading(_previousSpeech));
        _previousSpeech = text;

        // Como num chatbot: aparecem os pontinhos, e a MESMA bolha vira a fala.
        var typing = view.ShowTyping();
        await view.WaitAsync(view.Pacing.Thinking(text));
        await view.SpeakAsync(typing, text);
    }

    public void ShowBoard(GuidedBoard board)
    {
        if (frame is null) return;   // os fluxos sem verificações (compartilhamento) não têm quadro
        frame.View.Update(board);
        UpdateSubtitle(board);
    }

    public void SetProtocol(string protocol)
    {
        if (frame is null) return;
        frame.View.Protocol = protocol;
        frame.SetProtocol(protocol);
    }

    /// <summary>A tela do fim do quadro está à vista: conclusão, avaliação e "encerrado" ficam nela, sem abrir a conversa.</summary>
    private bool OnFinale => frame is not null && !_conversationOpen && frame.View.IsFinale;

    /// <summary>
    /// "Impressora não imprime · Impressora X": as impressoras que a pessoa marcou, depois que ela escolheu. Fica como estava
    /// enquanto o quadro não souber (por exemplo, durante a conferência, quando os cartões voltam ao estado inicial).
    /// </summary>
    private void UpdateSubtitle(GuidedBoard board)
    {
        if (!board.HasRanking) return;
        var names = board.Printers
            .Where(p => p.StateText != GuidedNotPrintingFlow.NotAnalysedText && !p.IsVirtual)
            .Select(p => p.Name).ToList();
        if (names.Count == 0) return;
        frame!.SetSubtitle(names.Count switch
        {
            1 or 2 => $"{Title} · {string.Join(" e ", names)}",
            _ => $"{Title} · {names[0]} e mais {names.Count - 1}"
        });
    }

    private const string Title = "Impressora não imprime";

    public Task<bool> ConfirmAsync(ConfirmationPrompt prompt, CancellationToken cancellationToken)
    {
        if (OnBoard)
        {
            // A oferta da página de teste mora no cartão de fechamento; a correção, no cartão da causa.
            var testPage = prompt.ActionId == PrinterActionIds.PrintTestPage;
            // A instalação de driver diz o que faz no botão ("Instalar o driver"), como na tela 2 do desenho.
            var installsDriver = AutomationPlatform.Diagnostics.Printing.Drivers.DriverCatalog.Default.FindByAction(prompt.ActionId) is { Package: not null };
            return frame!.View.AskAsync(testPage ? QuestionSlot.Closing : QuestionSlot.Cause, GuidedSpeech.ConfirmText(prompt, AppComposition.IsAdministrator),
            [
                new ChatButton<bool>(testPage ? GuidedSpeech.PrintTestPage : installsDriver ? GuidedSpeech.InstallDriver : GuidedSpeech.Yes, true, Primary: true),
                new ChatButton<bool>(GuidedSpeech.NotNow, false)
            ], cancellationToken, prompt.ActionId);
        }

        return view.AskAsync(GuidedSpeech.ConfirmText(prompt, AppComposition.IsAdministrator),
        [
            new ChatButton<bool>(GuidedSpeech.Yes, true, Primary: true),
            new ChatButton<bool>(GuidedSpeech.NotNow, false)
        ], cancellationToken);
    }

    public Task<Choice?> ChooseAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken)
    {
        IReadOnlyList<ChatButton<Choice?>> buttons =
        [
            .. options.Select(o => new ChatButton<Choice?>(o.Label, o, Primary: true)),
            new ChatButton<Choice?>(GuidedSpeech.Cancel, null)
        ];
        return OnBoard
            ? frame!.View.AskAsync(QuestionSlot.Closing, question, buttons, cancellationToken)
            : view.AskAsync(question, buttons, cancellationToken);
    }

    public Task<IReadOnlyList<Choice>?> ChooseManyAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken) =>
        OnBoard
            ? frame!.View.AskManyAsync(question, options, cancellationToken)
            : view.AskManyAsync(question, options, cancellationToken);

    public Task<PhysicalActionReply> RequestPhysicalAsync(string instruction, CancellationToken cancellationToken)
    {
        IReadOnlyList<ChatButton<PhysicalActionReply>> buttons =
        [
            new ChatButton<PhysicalActionReply>(GuidedSpeech.Done, PhysicalActionReply.Done, Primary: true),
            new ChatButton<PhysicalActionReply>(GuidedSpeech.CouldNot, PhysicalActionReply.Skipped),
            new ChatButton<PhysicalActionReply>(GuidedSpeech.Cancel, PhysicalActionReply.Cancel)
        ];
        return OnBoard
            ? frame!.View.AskAsync(QuestionSlot.Cause, instruction, buttons, cancellationToken)
            : view.AskAsync(instruction, buttons, cancellationToken);
    }

    public Task<ResolutionAnswer> AskResolvedAsync(string question, CancellationToken cancellationToken)
    {
        // Depois da página de teste: a tela 5 do desenho ("Como saiu a etiqueta?"), com três respostas.
        if (OnBoard && question.StartsWith("A página de teste saiu", StringComparison.Ordinal))
            return frame!.View.AskTestResultAsync(cancellationToken);
        if (OnBoard)
            return frame!.View.AskAsync(QuestionSlot.Closing, question,
            [
                new ChatButton<ResolutionAnswer>(GuidedSpeech.PrintedFine, ResolutionAnswer.Worked, Primary: true),
                new ChatButton<ResolutionAnswer>(GuidedSpeech.NotYet, ResolutionAnswer.StillNotWorking),
                new ChatButton<ResolutionAnswer>(GuidedSpeech.CannotTest, ResolutionAnswer.CannotTest)
            ], cancellationToken);

        return view.AskAsync(question,
        [
            new ChatButton<ResolutionAnswer>(GuidedSpeech.Worked, ResolutionAnswer.Worked, Primary: true),
            new ChatButton<ResolutionAnswer>(GuidedSpeech.StillBroken, ResolutionAnswer.StillNotWorking),
            new ChatButton<ResolutionAnswer>(GuidedSpeech.CannotTest, ResolutionAnswer.CannotTest)
        ], cancellationToken);
    }

    /// <summary>O cartão só existe no quadro de verificação; fora dele (fluxos em conversa), segue sem cartão.</summary>
    public Task<PrinterCardReply> ReviewInstalledPrinterAsync(InstalledPrinterCard card, CancellationToken cancellationToken) =>
        OnBoard ? frame!.View.AskPrinterCardAsync(card, cancellationToken) : Task.FromResult(PrinterCardReply.Close);

    public Task<ServiceFeedback> CollectFeedbackAsync(CancellationToken cancellationToken) =>
        OnFinale ? frame!.View.AskFeedbackAsync(cancellationToken) : view.AskFeedbackAsync(cancellationToken);

    public Task<string?> AskTextAsync(TextPrompt prompt, CancellationToken cancellationToken) => view.AskTextAsync(prompt, cancellationToken);

    public async Task ShowExplanationAsync(StepExplained step, CancellationToken cancellationToken)
    {
        await view.WaitAsync(view.Pacing.Reading(_previousSpeech));
        _previousSpeech = step.Title;
        await view.ShowExplanationAsync(step.Title, step.Note, step.Transcript);
    }

    public async Task ShowInfoCardAsync(InfoCard card, CancellationToken cancellationToken)
    {
        await view.WaitAsync(view.Pacing.Reading(_previousSpeech));
        await view.ShowCardAsync(new ChatMessage(ChatKind.Conclusion, card.Title, ChatTone.Good, null, card.Lines, card.CopyText, GuidedSpeech.CopyData, Keep: true));
    }

    public Task ShowClosedAsync(CancellationToken cancellationToken)
    {
        if (!OnFinale) return SpeakAsync(GuidedSpeech.Closed, cancellationToken);
        frame!.View.ShowClosed();
        return Task.CompletedTask;
    }

    public async Task ShowConclusionAsync(ChatMessage conclusion, CancellationToken cancellationToken)
    {
        // Depois do teste, o fim é a tela própria do quadro (resultado, história e avaliação).
        if (OnFinale)
        {
            frame!.View.ShowConclusion(conclusion);
            return;
        }
        // Nos outros fins, é conversa: a conclusão, a avaliação e o "encerrado" aparecem embaixo do quadro, que fica como estava.
        if (frame is not null && !_conversationOpen)
        {
            _conversationOpen = true;
            frame.ShowConversation();
        }
        await view.WaitAsync(view.Pacing.Reading(_previousSpeech));
        await view.ShowCardAsync(conclusion);
    }
}
