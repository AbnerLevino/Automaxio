using AutomationPlatform.Contracts;
using AutomationPlatform.Host.Desktop.Chat;

namespace AutomationPlatform.Host.Desktop.Guided;

/// <summary>
/// O que o apresentador precisa que a tela saiba fazer. A implementação real (WPF) desenha; a dos testes
/// só anota o que foi pedido. Assim a ordem e as regras da apresentação são testadas sem janela.
/// </summary>
public interface IGuidedScreen
{
    Task SpeakAsync(string text, CancellationToken cancellationToken);

    /// <summary>Mostra o quadro (cria na primeira vez, atualiza nas seguintes).</summary>
    void ShowBoard(GuidedBoard board);

    /// <summary>O protocolo deste atendimento (o que o usuário leva ao suporte), conhecido desde o começo. Quem não o mostra ignora.</summary>
    void SetProtocol(string protocol) { }

    Task<bool> ConfirmAsync(ConfirmationPrompt prompt, CancellationToken cancellationToken);
    Task<Choice?> ChooseAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken);
    /// <summary>Pergunta "quais?": a pessoa marca uma ou mais opções. Null = cancelou. Quem só sabe escolher uma devolve a única escolhida.</summary>
    async Task<IReadOnlyList<Choice>?> ChooseManyAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken)
    {
        var one = await ChooseAsync(question, options, cancellationToken);
        return one is null ? null : [one];
    }

    Task<PhysicalActionReply> RequestPhysicalAsync(string instruction, CancellationToken cancellationToken);
    Task<ResolutionAnswer> AskResolvedAsync(string question, CancellationToken cancellationToken);

    Task ShowConclusionAsync(ChatMessage conclusion, CancellationToken cancellationToken);

    /// <summary>Pede a avaliação e o comentário do usuário. Tudo é opcional: devolve o que ele preencheu (pode vir vazio).</summary>
    Task<ServiceFeedback> CollectFeedbackAsync(CancellationToken cancellationToken);

    /// <summary>Pede um texto (o endereço do servidor, uma senha). Null = a pessoa cancelou. Quem não sabe pedir texto responde "cancelou".</summary>
    Task<string?> AskTextAsync(TextPrompt prompt, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    /// <summary>Um comando que a automação vai dar, com o "Ver mais" que explica o que ele faz.</summary>
    Task ShowExplanationAsync(StepExplained step, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Um cartão de informação (endereço do servidor, senha gerada), com botão de copiar quando há o que copiar.</summary>
    Task ShowInfoCardAsync(InfoCard card, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>O cartão "Sua impressora está no Windows". Quem não sabe mostrá-lo responde "seguir" (nunca inventa edição).</summary>
    Task<PrinterCardReply> ReviewInstalledPrinterAsync(InstalledPrinterCard card, CancellationToken cancellationToken) =>
        Task.FromResult(PrinterCardReply.Close);

    /// <summary>Mostra que o atendimento terminou e deixa a tela pronta para um novo.</summary>
    Task ShowClosedAsync(CancellationToken cancellationToken);
}
