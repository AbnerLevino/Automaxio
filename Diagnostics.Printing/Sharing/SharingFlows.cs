using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>O que a janela precisa de um fluxo guiado: rodar, e devolver o relatório parcial se o atendimento parar no meio.</summary>
public interface IGuidedFlow
{
    Guid ReportId { get; }
    Task<DiagnosticReport> RunAsync(IProgress<GuidedEvent> events, CancellationToken cancellationToken = default);
    DiagnosticReport AbandonedReport(string reason);
}

/// <summary>
/// O esqueleto dos fluxos do compartilhamento: guarda a linha do tempo e as ações, monta o relatório no fim (ou o parcial, se o
/// atendimento parar) e transforma exceção em relatório de falha. Cada fluxo só escreve <see cref="RunCoreAsync"/>.
/// </summary>
public abstract class SharingFlowBase(string diagnosticId, IUserInteraction user, TimeProvider? clock) : IGuidedFlow
{
    /// <summary>
    /// Mudar o firewall, o registro, os serviços e as contas exige administrador. Sem isso o Windows recusa CADA passo, e a pessoa só
    /// veria "o Windows não permitiu" repetido: melhor dizer logo, uma vez, o que fazer. Nada foi alterado.
    /// </summary>
    protected static FlowOutcome AdministratorRequired(string whatItNeeds) =>
        new(new FlowClosing(FlowResult.NotResolved, ClosingBasis.None,
                $"Este programa não está rodando como administrador, e {whatItNeeds} exige isso. Nada foi alterado. " +
                "Feche a janela e abra de novo com o botão direito → \"Executar como administrador\"."),
            "O programa não tem poder de administrador para fazer o que o compartilhamento precisa.", OverallStatus.Inconclusive);

    protected sealed record FlowOutcome(FlowClosing Closing, string Summary, OverallStatus Status);

    /// <summary>Lançada para encerrar o fluxo de qualquer ponto com um fechamento já decidido.</summary>
    protected sealed class StopFlow(FlowOutcome outcome) : Exception
    {
        public FlowOutcome Outcome { get; } = outcome;
    }

    protected readonly TimeProvider Clock = clock ?? TimeProvider.System;
    protected GuidedTimeline Timeline { get; } = new(clock ?? TimeProvider.System);
    private readonly List<ActionRecord> _actions = [];
    private DateTimeOffset? _started;

    public Guid ReportId { get; } = Guid.NewGuid();

    /// <summary>Toda pergunta passa por aqui: a pergunta e a resposta vão para a linha do tempo (texto digitado fica de fora).</summary>
    protected IUserInteraction User => Timeline.Wrap(user);

    protected abstract Task<FlowOutcome> RunCoreAsync(IProgress<GuidedEvent> events, CancellationToken ct);

    public async Task<DiagnosticReport> RunAsync(IProgress<GuidedEvent> events, CancellationToken cancellationToken = default)
    {
        var started = Clock.GetUtcNow();
        lock (_actions) _started = started;
        events = Timeline.Wrap(events);
        try
        {
            FlowOutcome outcome;
            try { outcome = await RunCoreAsync(events, cancellationToken); }
            catch (StopFlow stop) { outcome = stop.Outcome; }

            events.Report(new FlowClosed(outcome.Closing));
            return Report(started, ExecutionStatus.Completed, outcome.Status, outcome.Summary, outcome.Closing, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Failure(started, ExecutionStatus.Cancelled, "O atendimento foi cancelado antes de terminar.", "Cancelado pelo solicitante.");
        }
        catch (UnauthorizedAccessException ex)
        {
            return Failure(started, ExecutionStatus.PermissionDenied, "Sem permissão para fazer o que era preciso. O programa precisa rodar como administrador.", $"{ex.GetType().Name}: {ex.Message}");
        }
        catch (Exception ex)
        {
            return Failure(started, ExecutionStatus.Failed, "Ocorreu uma falha técnica durante o atendimento.", $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    public DiagnosticReport AbandonedReport(string reason)
    {
        DateTimeOffset? started;
        lock (_actions) started = _started;
        var closing = new FlowClosing(FlowResult.Abandoned, ClosingBasis.None, reason);
        var timeline = Timeline.Snapshot().Append(new TimelineEntry(Clock.GetUtcNow(), TimelineKind.Interrupted, reason)).ToList();
        return Report(started ?? Clock.GetUtcNow(), ExecutionStatus.Cancelled, OverallStatus.NotEvaluated,
            $"O atendimento parou antes do fim. {reason}", closing, "Atendimento interrompido.") with { Timeline = timeline };
    }

    protected void AddAction(ActionRecord record) { lock (_actions) _actions.Add(record); }

    /// <summary>Corrige o resultado do último registro de um passo (a conexão que veio depois é a verificação independente dele).</summary>
    protected void SetLastStatus(string actionId, ActionStatus status, string summary)
    {
        lock (_actions)
        {
            var at = _actions.FindLastIndex(a => a.ActionId == actionId);
            if (at >= 0) _actions[at] = _actions[at] with { Status = status, Summary = summary, CompletedAtUtc = Clock.GetUtcNow() };
        }
    }

    protected ActionRecord StepRecord(SharingStep step, ActionStatus status, string summary) => new()
    {
        ActionId = step.Id, DisplayName = step.Name, Level = ActionLevel.N2,
        StartedAtUtc = Clock.GetUtcNow(), CompletedAtUtc = Clock.GetUtcNow(), Status = status, Confirmed = true, Summary = summary
    };

    /// <summary>
    /// Se o computador está em um domínio, as políticas da empresa podem desfazer os ajustes: avisa e para, a não ser que o
    /// técnico mande continuar.
    /// </summary>
    protected async Task StopIfDomainAsync(INetworkProbe probe, CancellationToken ct)
    {
        if (probe.IsDomainJoined() != true) return;
        var choice = await User.ChooseAsync(
            "Este computador está em um domínio: a rede é gerenciada por política, e os ajustes podem ser desfeitos. O que faço?",
            [new Choice("stop", "Parar (recomendado)"), new Choice("go", "Sou o técnico: continuar mesmo assim")], ct);
        if (choice?.Id != "go")
            throw new StopFlow(Done(FlowResult.NotResolved, ClosingBasis.None,
                "Parei porque este computador está em um domínio. Nada foi alterado: fale com quem administra a rede.",
                "Computador em domínio: nada foi alterado.", OverallStatus.Inconclusive));
    }

    /// <summary>Antes de cada passo mostra o título com o "Ver mais"; depois registra o que aconteceu.</summary>
    protected sealed class ExplainingRunner(
        SharingFlowBase flow, ISharingStepRunner inner, KnowledgeTable table, IProgress<GuidedEvent> events, ActionStatus whenApplied)
        : ISharingStepRunner
    {
        public async Task<StepResult> ApplyAsync(string stepId, CancellationToken ct)
        {
            var step = table.Step(stepId);
            events.Report(new StepExplained($"Aplicando: {step.Name}", step.Note));
            var result = await inner.ApplyAsync(stepId, ct);
            flow.AddAction(flow.StepRecord(step, result.Applied ? whenApplied : ActionStatus.ExecutionFailed, result.Detail));
            if (!result.Applied) Say(events, $"Não consegui aplicar \"{step.Name}\": {result.Detail}");
            return result;
        }
    }

    protected static void Say(IProgress<GuidedEvent> events, string message) => events.Report(new Narration(message));

    private DiagnosticReport Report(
        DateTimeOffset started, ExecutionStatus execution, OverallStatus overall, string summary, FlowClosing closing, string? error)
    {
        List<ActionRecord> actions;
        lock (_actions) actions = [.. _actions];
        return new DiagnosticReport
        {
            ReportId = ReportId, DiagnosticId = diagnosticId, ExecutionStatus = execution, OverallStatus = overall,
            StartedAtUtc = started, CompletedAtUtc = Clock.GetUtcNow(),
            Summary = $"{summary} Conclusão: {closing.Message}", ErrorMessage = error, Actions = actions, Closing = closing,
            Timeline = Timeline.Snapshot()
        };
    }

    private DiagnosticReport Failure(DateTimeOffset started, ExecutionStatus status, string summary, string error)
    {
        List<ActionRecord> actions;
        lock (_actions) actions = [.. _actions];
        return new DiagnosticReport
        {
            ReportId = ReportId, DiagnosticId = diagnosticId, ExecutionStatus = status, OverallStatus = OverallStatus.NotEvaluated,
            StartedAtUtc = started, CompletedAtUtc = Clock.GetUtcNow(), Summary = summary, ErrorMessage = error, Actions = actions,
            Limitations = ["Nenhuma conclusão foi tirada: a execução não terminou normalmente."], Timeline = Timeline.Snapshot()
        };
    }

    protected static FlowOutcome Done(FlowResult result, ClosingBasis basis, string message, string summary, OverallStatus status) =>
        new(new FlowClosing(result, basis, message), summary, status);

    /// <summary>"• Nome (risco)" para a lista de passos que a pessoa vai aprovar.</summary>
    protected static string Bullet(SharingStep step) =>
        $"• {step.Name}{step.Risk switch { StepRisk.High => " (reduz bastante a proteção)", StepRisk.Medium => " (reduz um pouco a proteção)", _ => "" }}";
}

/// <summary>"Restaurar proteções": desfaz, na ordem inversa, o que o diário guardou, depois de uma confirmação com a lista.</summary>
public sealed class GuidedRestoreFlow(
    IUndoJournal journal, ISharingSystem system, KnowledgeTable table, IUserInteraction user, TimeProvider? clock = null,
    Func<bool>? isAdministrator = null, IPrinterSharing? sharing = null)
    : SharingFlowBase("printing.share-restore", user, clock)
{
    protected override async Task<FlowOutcome> RunCoreAsync(IProgress<GuidedEvent> events, CancellationToken ct)
    {
        var entries = journal.Entries.Where(e => e.IsActive && SharingRestorer.CanUndo(table, e)).ToList();
        if (entries.Count > 0 && isAdministrator is not null && !isAdministrator())
            return AdministratorRequired("restaurar essas configurações");

        if (entries.Count == 0)
            return Done(FlowResult.Resolved, ClosingBasis.ObjectiveVerification, "Não há nenhuma mudança minha para desfazer neste computador.", "Nada a restaurar.", OverallStatus.NoProblemDetected);

        var prompt = new ConfirmationPrompt("share-restore", "Restaurar proteções",
            $"Fiz {entries.Count} mudança(s) neste computador. Quer que eu desfaça?\n"
            + string.Join("\n", entries.Select(e => "• " + SharingRestorer.Name(table, e.StepId)))
            + "\nA impressora já conectada pode deixar de funcionar.", ActionLevel.N1);
        if (!await User.ConfirmAsync(prompt, ct))
            return Done(FlowResult.Cancelled, ClosingBasis.None, "Você preferiu não desfazer agora. Nada foi alterado.", "Restauração não confirmada.", OverallStatus.NotEvaluated);

        var result = await SharingRestorer.RestoreAsync(journal, system, table, ct, sharing);
        Timeline.Add(TimelineKind.TechnicalNote, $"Proteções restauradas: {result.Restored} mudança(s).", GuidedTimeline.D("type", "share-restore", "restored", result.Restored.ToString()));
        return result.Failures.Count == 0
            ? Done(FlowResult.Resolved, ClosingBasis.ObjectiveVerification, $"Desfiz {result.Restored} mudança(s).", "Proteções restauradas.", OverallStatus.NoProblemDetected)
            : Done(FlowResult.NotResolved, ClosingBasis.None,
                $"Desfiz {result.Restored} mudança(s), mas {result.Failures.Count} não deu: {string.Join("; ", result.Failures)}. O histórico mostra a situação de cada uma.",
                "Restauração parcial.", OverallStatus.ProblemConfirmed);
    }
}
