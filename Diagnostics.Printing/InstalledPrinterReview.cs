using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing.Drivers;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>O que o cartão "Sua impressora está no Windows" precisa para ler e mudar a fila. Null no fluxo = sem cartão.</summary>
public sealed record InstalledPrinterTools(
    IPrintSystemProvider System, IPrinterConnectionProvider Connection, IPrinterSettings Settings, IElevatedExecutor Elevated);

/// <summary>Como o cartão terminou: a fila com o nome atual e, se a pessoa mandou a página de teste, o registro dela.</summary>
public sealed record ReviewOutcome(string? PrinterName, ActionRecord? TestPage);

/// <summary>
/// O ciclo do cartão: lê o Windows → mostra → a pessoa salva, pede a página de teste ou segue → valida → aplica → lê de novo.
/// Tudo que o cartão mostra vem da leitura NOVA (nunca do que foi digitado). Só aparece com a conferência "pronta"; renomear
/// que pede administrador é avisado no próprio cartão antes de salvar. Cada mudança é uma ação registrada no relatório.
/// </summary>
public sealed class InstalledPrinterReview(InstalledPrinterTools tools, IActionCatalog catalog, IActionRunner runner)
{
    /// <summary>A pessoa clicou no botão: a confirmação já foi dada ali, sem uma segunda pergunta.</summary>
    private sealed class FromCard : IConfirmation
    {
        public static readonly FromCard Instance = new();
        public Task<bool> ConfirmAsync(ConfirmationPrompt prompt, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    /// <param name="recheck">Roda depois de cada "Salvar" que mudou algo no Windows (o fluxo relê as verificações e as causas); null = não relê.</param>
    public async Task<ReviewOutcome> RunAsync(
        DriverModel model, IUserInteraction user, List<ActionRecord> actions, IProgress<GuidedEvent> events, CancellationToken ct,
        Func<Task>? recheck = null)
    {
        string? message = null;
        var isError = false;
        string? current = null;

        while (true)
        {
            var conference = await QueueConference.ReadAsync(tools.System, tools.Connection, model, ct);
            if (conference is not { Outcome: ConferenceOutcome.Ready, Queue: { } queue }) return new(current, null);
            current = queue.Name;

            var canAdminister = await tools.Settings.CanAdministerAsync(queue.Name, ct);
            var mode = await tools.System.GetDefaultPrinterModeAsync(ct);
            var card = new InstalledPrinterCard(
                queue.Name, model.DisplayName, conference.Port!, queue.DriverName ?? "", queue.IsDefault == true,
                RenameNeedsAdministrator: canAdminister != true,
                WindowsManagesDefault: mode.IsConsulted && mode.Items.FirstOrDefault()?.WindowsManagesDefault == true,
                message, isError);

            var reply = await user.ReviewInstalledPrinterAsync(card, ct);
            (message, isError) = (null, false);

            switch (reply.Command)
            {
                case PrinterCardCommand.Close:
                    return new(current, null);

                case PrinterCardCommand.PrintTestPage:
                    if (catalog.Find(PrinterActionIds.PrintTestPage) is not { } testPage)
                    {
                        (message, isError) = ("A página de teste não está disponível.", true);
                        continue;
                    }
                    var printed = await RunAsync(testPage, new ActionTarget(queue.Name), actions, events, ct);
                    if (printed.Status is ActionStatus.Resolved or ActionStatus.Inconclusive) return new(current, printed);
                    (message, isError) = (printed.Summary, true);
                    continue;

                case PrinterCardCommand.Save:
                    var before = actions.Count;
                    (message, isError) = await SaveAsync(card, reply, actions, events, ct);
                    // Algo foi executado (mesmo que só parte): o Windows pode ter mudado, então as causas são relidas.
                    if (recheck is not null && actions.Skip(before).Any(Changed)) await recheck();
                    continue;
            }
        }
    }

    private async Task<(string Message, bool IsError)> SaveAsync(
        InstalledPrinterCard card, PrinterCardReply reply, List<ActionRecord> actions, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        var newName = reply.Name?.Trim() ?? card.Name;
        var renaming = !string.Equals(newName, card.Name, StringComparison.Ordinal);
        var makingDefault = reply.MakeDefault && !card.IsDefault;   // desmarcar não "tira" a padrão: o Windows precisa de outra
        if (!renaming && !makingDefault) return ("Nada mudou.", false);

        var name = card.Name;
        if (renaming)
        {
            var queues = await tools.System.GetPrinterStatesAsync(ct);
            if (!queues.IsConsulted) return ("Não consegui ler as impressoras para conferir o nome. Nada foi alterado.", true);
            if (PrinterNameRules.Problem(newName, card.Name, [.. queues.Items.Select(q => q.Name)]) is { } problem) return (problem, true);

            var rename = new RenamePrinterAction(tools.System, tools.Settings, tools.Elevated, card.RenameNeedsAdministrator);
            var renamed = await RunAsync(rename, new ActionTarget(card.Name, newName), actions, events, ct);
            if (renamed.Status != ActionStatus.Resolved) return (renamed.Summary, true);
            name = newName;
        }

        if (makingDefault)
        {
            var made = await RunAsync(new MakeDefaultPrinterAction(tools.System, tools.Settings), new ActionTarget(name), actions, events, ct);
            if (made.Status != ActionStatus.Resolved) return (made.Summary, true);
        }

        return ("Alterações salvas. Conferi no Windows.", false);
    }

    /// <summary>A ação chegou a executar (houve efeito a reler), em vez de parar na pré-condição ou falhar antes.</summary>
    private static bool Changed(ActionRecord record) =>
        record.Status is ActionStatus.Resolved or ActionStatus.NotResolved or ActionStatus.Inconclusive;

    private async Task<ActionRecord> RunAsync(
        IRemediationAction action, ActionTarget target, List<ActionRecord> actions, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        var record = await runner.RunAsync(action, target, FromCard.Instance, ct);
        lock (actions) actions.Add(record);
        events.Report(new ActionFinished(record));
        return record;
    }
}
