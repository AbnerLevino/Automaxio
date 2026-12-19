using System.Globalization;
using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>Como cada linha do histórico é escrita para a pessoa. Nunca há senha numa linha.</summary>
public static class SharingHistory
{
    public static string Line(KnowledgeTable table, JournalEntry entry)
    {
        var (before, after) = Change(entry);
        var situation = entry.UndoneAtUtc is { } undone ? $"desfeita em {When(undone)}"
            : entry.Refusal is { } why ? $"não desfiz: {why}"
            : SharingRestorer.CanUndo(table, entry) ? "ativa" : "fica (não se desfaz)";
        return $"{When(entry.AtUtc)} · {SharingRestorer.Name(table, entry.StepId)} · {before} → {after} · {situation}";
    }

    private static string When(DateTimeOffset at) => at.ToLocalTime().ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);

    private static (string Before, string After) Change(JournalEntry entry) => entry.Kind switch
    {
        "dword" => (entry.Previous?.ToString(CultureInfo.InvariantCulture) ?? "não existia", entry.Applied?.ToString(CultureInfo.InvariantCulture) ?? "ajustado"),
        "guest" => ("Convidado desativado", "ativo"),
        "user" => ("conta não existia", "criada"),
        "credential" => ($"sem credencial de {entry.Target}", "guardada"),
        "firewall" => (Profiles(entry.Previous), Profiles(entry.Applied)),
        "service" => (StartMode(entry.Previous), StartMode(entry.Applied)),
        "share" => ($"{entry.Name} sem compartilhar", "compartilhada"),
        _ => ("?", "?")
    };

    /// <summary>Em quais redes a regra está ligada (1 domínio, 2 privada, 4 pública).</summary>
    public static string Profiles(int? mask) => mask is not { } m ? "?" : m == 0 ? "desligado"
        : "ligado em " + string.Join(", ", new[] { (1, "domínio"), (2, "privada"), (4, "pública") }.Where(p => (m & p.Item1) != 0).Select(p => p.Item2));

    private static string StartMode(int? mode) => mode switch { 2 => "automático", 3 => "manual", 4 => "desativado", _ => "?" };
}

/// <summary>"Histórico": mostra cada mudança e desfaz uma linha ou todas, sempre com confirmação.</summary>
public sealed class GuidedRestoreFlow(
    IUndoJournal journal, ISharingSystem system, KnowledgeTable table, IUserInteraction user, TimeProvider? clock = null,
    Func<bool>? isAdministrator = null, IPrinterSharing? sharing = null)
    : SharingFlowBase("printing.share-restore", user, clock)
{
    private const string All = "all", Exit = "exit";

    protected override async Task<FlowOutcome> RunCoreAsync(IProgress<GuidedEvent> events, CancellationToken ct)
    {
        if (journal.Entries.Count == 0)
            return Done(FlowResult.Resolved, ClosingBasis.ObjectiveVerification, "Não há nenhuma mudança minha registrada neste computador.", "Nada a restaurar.", OverallStatus.NoProblemDetected);

        var restored = 0;
        var failures = new List<string>();
        while (true)
        {
            var lines = journal.Entries.Select(e => SharingHistory.Line(table, e)).ToList();
            events.Report(new InfoCard("Histórico do compartilhamento", lines, string.Join(Environment.NewLine, lines)));

            var active = journal.Entries.Where(e => e.IsActive && SharingRestorer.CanUndo(table, e)).ToList();
            if (active.Count == 0) break;

            var options = new List<Choice> { new(All, $"Desfazer tudo ({active.Count})") };
            options.AddRange(active.AsEnumerable().Reverse().Select(e => new Choice(e.Id.ToString(), $"Desfazer: {SharingHistory.Line(table, e)}")));
            options.Add(new Choice(Exit, "Encerrar"));
            var choice = await User.ChooseAsync("O que você quer fazer?", options, ct);
            if (choice is null || choice.Id == Exit) break;

            if (isAdministrator is not null && !isAdministrator())
                return AdministratorRequired("restaurar essas configurações");

            var chosen = choice.Id == All ? active : active.Where(e => e.Id.ToString() == choice.Id).ToList();
            var prompt = new ConfirmationPrompt("share-restore", "Desfazer",
                $"Vou desfazer {chosen.Count} mudança(s):\n" + string.Join("\n", chosen.Select(e => "• " + SharingRestorer.Name(table, e.StepId)))
                + "\nA impressora compartilhada ou conectada pode deixar de funcionar.", ActionLevel.N1);
            if (!await User.ConfirmAsync(prompt, ct)) continue;

            var result = await SharingRestorer.RestoreAsync(journal, system, table, ct, sharing, choice.Id == All ? null : chosen[0].Id);
            restored += result.Restored;
            failures.AddRange(result.Failures);
            Say(events, result.Failures.Count == 0 ? $"Desfiz {result.Restored} mudança(s)." : $"Não deu para desfazer: {string.Join("; ", result.Failures)}.");
        }

        if (restored > 0)
            Timeline.Add(TimelineKind.TechnicalNote, $"Proteções restauradas: {restored} mudança(s).",
                GuidedTimeline.D("type", "share-restore", "restored", restored.ToString(CultureInfo.InvariantCulture)));

        if (failures.Count > 0)
            return Done(FlowResult.NotResolved, ClosingBasis.None,
                $"Desfiz {restored} mudança(s), mas {failures.Count} não deu. O histórico mostra a situação de cada uma.", "Restauração parcial.", OverallStatus.ProblemConfirmed);
        return restored > 0
            ? Done(FlowResult.Resolved, ClosingBasis.ObjectiveVerification, $"Desfiz {restored} mudança(s).", "Proteções restauradas.", OverallStatus.NoProblemDetected)
            : Done(FlowResult.Cancelled, ClosingBasis.None, "Nada foi alterado.", "Histórico consultado.", OverallStatus.NotEvaluated);
    }
}
