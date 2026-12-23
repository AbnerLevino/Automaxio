using AutomationPlatform.Contracts;

namespace AutomationPlatform.Tests;

/// <summary>
/// Interação com respostas programadas, na ordem em que as perguntas chegam. Pergunta sem resposta
/// programada falha o teste: o fluxo não pode perguntar nada que o teste não esperava.
/// </summary>
public sealed class FakeUserInteraction : IUserInteraction
{
    private readonly Queue<bool> _confirmations = new();
    private readonly Queue<string?> _choices = new();
    private readonly Queue<PhysicalActionReply> _physical = new();
    private readonly Queue<ResolutionAnswer> _resolved = new();
    private readonly Queue<string?> _texts = new();
    private readonly Queue<string[]> _many = new();

    public List<ConfirmationPrompt> Confirmed { get; } = [];
    public List<string> Questions { get; } = [];
    /// <summary>Os rótulos das opções de cada pergunta "qual?" que foi feita, na ordem.</summary>
    public List<IReadOnlyList<string>> Offered { get; } = [];
    public List<string> PhysicalRequests { get; } = [];
    /// <summary>As perguntas de texto feitas. O que a pessoa digitou fica só na fila de respostas.</summary>
    public List<TextPrompt> TextPrompts { get; } = [];

    /// <summary>Roda quando chega um pedido de ação física: o teste usa para "consertar" o computador falso, como o usuário faria.</summary>
    public Action? OnPhysicalAction { get; set; }

    public FakeUserInteraction WillConfirm(params bool[] answers) { foreach (var a in answers) _confirmations.Enqueue(a); return this; }
    /// <summary>Id da opção escolhida; null = o usuário cancelou.</summary>
    public FakeUserInteraction WillChoose(params string?[] ids) { foreach (var i in ids) _choices.Enqueue(i); return this; }
    public FakeUserInteraction WillDoPhysical(params PhysicalActionReply[] replies) { foreach (var r in replies) _physical.Enqueue(r); return this; }
    public FakeUserInteraction WillAnswerResolved(params ResolutionAnswer[] answers) { foreach (var a in answers) _resolved.Enqueue(a); return this; }

    /// <summary>O texto digitado; null = a pessoa cancelou.</summary>
    public FakeUserInteraction WillType(params string?[] texts) { foreach (var t in texts) _texts.Enqueue(t); return this; }

    public Task<string?> AskTextAsync(TextPrompt prompt, CancellationToken cancellationToken)
    {
        TextPrompts.Add(prompt);
        return Task.FromResult(Next(_texts, "texto"));
    }

    public Task<bool> ConfirmAsync(ConfirmationPrompt prompt, CancellationToken cancellationToken)
    {
        Confirmed.Add(prompt);
        return Task.FromResult(Next(_confirmations, "confirmação"));
    }

    /// <summary>Quais opções marcar na próxima pergunta "quais?" (os ids). Sem isso, vale a escolha única programada, e sem nada, marca TODAS.</summary>
    public FakeUserInteraction WillChooseMany(params string[][] selections) { foreach (var s in selections) _many.Enqueue(s); return this; }

    public Task<IReadOnlyList<Choice>?> ChooseManyAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken)
    {
        Questions.Add(question);
        Offered.Add([.. options.Select(o => o.Label)]);
        if (_many.TryDequeue(out var ids)) return Task.FromResult<IReadOnlyList<Choice>?>([.. options.Where(o => ids.Contains(o.Id))]);
        if (_choices.TryDequeue(out var one))   // compatível com os testes de uma escolha só (null = cancelou)
            return Task.FromResult<IReadOnlyList<Choice>?>(one is null ? null : [options.Single(o => o.Id == one)]);
        return Task.FromResult<IReadOnlyList<Choice>?>(options);   // nada programado: a pessoa marcou todas
    }

    public Task<Choice?> ChooseAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken)
    {
        Questions.Add(question);
        Offered.Add([.. options.Select(o => o.Label)]);
        var id = Next(_choices, "escolha");
        if (id is null) return Task.FromResult<Choice?>(null);
        return Task.FromResult<Choice?>(options.Single(o => o.Id == id));
    }

    public Task<PhysicalActionReply> RequestPhysicalActionAsync(string instruction, CancellationToken cancellationToken)
    {
        PhysicalRequests.Add(instruction);
        var reply = Next(_physical, "ação física");
        if (reply == PhysicalActionReply.Done) OnPhysicalAction?.Invoke();
        return Task.FromResult(reply);
    }

    public Task<ResolutionAnswer> AskIfResolvedAsync(string question, CancellationToken cancellationToken)
    {
        Questions.Add(question);
        return Task.FromResult(Next(_resolved, "fechamento"));
    }

    private readonly Queue<PrinterCardReply> _cards = new();

    /// <summary>Cada cartão "Sua impressora está no Windows" mostrado, na ordem (com o que a leitura nova trouxe).</summary>
    public List<InstalledPrinterCard> Cards { get; } = [];

    /// <summary>O que a pessoa faz em cada cartão; sem resposta programada, segue (como a implementação padrão).</summary>
    public FakeUserInteraction WillReviewCard(params PrinterCardReply[] replies) { foreach (var r in replies) _cards.Enqueue(r); return this; }

    public Task<PrinterCardReply> ReviewInstalledPrinterAsync(InstalledPrinterCard card, CancellationToken cancellationToken)
    {
        Cards.Add(card);
        return Task.FromResult(_cards.Count > 0 ? _cards.Dequeue() : PrinterCardReply.Close);
    }

    private static T Next<T>(Queue<T> queue, string kind) =>
        queue.Count > 0 ? queue.Dequeue() : throw new InvalidOperationException($"Pergunta de {kind} sem resposta programada.");
}
