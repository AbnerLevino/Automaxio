namespace AutomationPlatform.Contracts;

/// <summary>Uma opção de uma pergunta de escolha. <see cref="Id"/> é estável; <see cref="Label"/> é o que o usuário lê.</summary>
/// <param name="Label">O texto completo da opção (é o que vai para a linha do tempo do relatório).</param>
/// <param name="Title">O nome curto para a tela; null = o <paramref name="Label"/>.</param>
/// <param name="Tags">Etiquetas curtas mostradas sob o nome (ex.: "Porta USB002").</param>
/// <param name="IsVirtual">Impressora que só gera arquivo: a tela a mostra separada das físicas.</param>
/// <param name="Warning">Uma etiqueta de atenção (ex.: "Conectada, sem driver"); null = nenhuma.</param>
public sealed record Choice(
    string Id, string Label, string? Title = null, IReadOnlyList<string>? Tags = null, bool IsVirtual = false, string? Warning = null);

/// <summary>Resposta a um pedido de ação física ("ligue a impressora e me avise").</summary>
public enum PhysicalActionReply
{
    /// <summary>O usuário diz que fez: o motor deve conferir de novo, sem presumir que deu certo.</summary>
    Done,
    /// <summary>O usuário não conseguiu ou não quis fazer. Segue-se sem a ação.</summary>
    Skipped,
    /// <summary>O usuário quer parar tudo. Nada mais é alterado.</summary>
    Cancel
}

/// <summary>Resposta à pergunta final "a impressão voltou a funcionar?".</summary>
public enum ResolutionAnswer
{
    Worked,
    StillNotWorking,
    /// <summary>A página (ou etiqueta) de teste saiu, mas em branco, cortada ou errada: não resolvido, com o detalhe no relatório.</summary>
    PrintedBlankOrWrong,
    /// <summary>A página de teste não saiu (nem avançou papel): não resolvido, com o detalhe no relatório.</summary>
    NothingPrinted,
    /// <summary>O usuário não pôde testar (ou cancelou a pergunta): vale só a verificação objetiva.</summary>
    CannotTest
}

/// <summary>
/// Como o motor conversa com o usuário. Terminal e janela implementam; os testes usam uma versão
/// com respostas programadas. Toda pergunta oferece saída segura: cancelar nunca altera nada.
/// Herda <see cref="IConfirmation"/> para o pipeline de ações aceitar qualquer interação.
/// </summary>
public interface IUserInteraction : IConfirmation
{
    /// <summary>Pergunta "qual?" com uma lista de opções. Devolve null quando o usuário cancela.</summary>
    Task<Choice?> ChooseAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken);

    /// <summary>Pede algo que só uma pessoa faz (cabo, botão, papel) e espera ela responder.</summary>
    Task<PhysicalActionReply> RequestPhysicalActionAsync(string instruction, CancellationToken cancellationToken);

    /// <summary>Fechamento humano: só a resposta do usuário (ou a verificação objetiva) define o texto final.</summary>
    Task<ResolutionAnswer> AskIfResolvedAsync(string question, CancellationToken cancellationToken);

    /// <summary>
    /// Pede um texto (o endereço do servidor, uma senha). Devolve null quando a pessoa cancela. Implementação padrão:
    /// quem não sabe pedir texto (terminal, testes antigos) responde "cancelou", nunca inventa uma resposta.
    /// </summary>
    Task<string?> AskTextAsync(TextPrompt prompt, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    /// <summary>
    /// Pergunta "quais?": a pessoa marca uma ou mais opções. Devolve null quando cancela. Implementação padrão: quem só sabe
    /// escolher uma (terminal, testes antigos) devolve a única escolhida, nunca inventa uma resposta.
    /// </summary>
    async Task<IReadOnlyList<Choice>?> ChooseManyAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken)
    {
        var one = await ChooseAsync(question, options, cancellationToken);
        return one is null ? null : [one];
    }

    /// <summary>
    /// Mostra o cartão "Sua impressora está no Windows" e espera a pessoa salvar, pedir a página de teste ou seguir.
    /// Implementação padrão: quem não sabe mostrar o cartão (terminal, testes antigos) responde "seguir", nunca inventa edição.
    /// </summary>
    Task<PrinterCardReply> ReviewInstalledPrinterAsync(InstalledPrinterCard card, CancellationToken cancellationToken) =>
        Task.FromResult(PrinterCardReply.Close);
}
