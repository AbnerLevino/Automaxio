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

/// <summary>
/// O fluxo do COMPUTADOR QUE TEM A IMPRESSORA: escolhe a impressora, liga o compartilhamento, prepara este computador para
/// receber conexões (pacote do servidor, com uma confirmação listando tudo) e mostra o que o técnico leva ao outro computador.
/// </summary>
public sealed class GuidedShareServerFlow(
    IPrintSystemProvider system, IPrinterSharing sharing, INetworkInfo network, KnowledgeTable table,
    ISharingStepRunner stepRunner, IActionRunner actionRunner, IActionCatalog catalog, IUserInteraction user, TimeProvider? clock = null,
    Func<bool>? isAdministrator = null)
    : SharingFlowBase("printing.share-server", user, clock)
{
    protected override async Task<FlowOutcome> RunCoreAsync(IProgress<GuidedEvent> events, CancellationToken ct)
    {
        Say(events, "Vou preparar este computador para compartilhar a impressora com os outros da rede.");
        if (isAdministrator is not null && !isAdministrator())
            return AdministratorRequired("compartilhar a impressora e liberar a rede (firewall, serviços e a proteção por senha)");

        // 1. A impressora: SEMPRE a lista, mesmo com uma física só (as virtuais, como o PDF, também aparecem e vêm marcadas).
        //    Ficam de fora só as conexões com impressoras de outros computadores (\servidor\nome): não há o que compartilhar nelas.
        var states = await system.GetPrinterStatesAsync(ct);
        if (!states.IsConsulted)
            return Done(FlowResult.Inconclusive, ClosingBasis.None, "Não consegui listar as impressoras deste computador.", "Não foi possível listar as impressoras.", OverallStatus.Inconclusive);

        var queues = states.Items.Where(p => !p.Name.StartsWith(@"\\", StringComparison.Ordinal)).ToList();
        if (queues.Count == 0)
            return Done(FlowResult.Inconclusive, ClosingBasis.None,
                "Não encontrei nenhuma impressora instalada neste computador. Ligue a impressora, espere o Windows instalá-la e comece de novo.",
                "Nenhuma impressora encontrada.", OverallStatus.Inconclusive);

        var options = queues.Select(q => new Choice(q.Name, PrinterClassifier.IsVirtualPort(q.PortName) ? $"{q.Name} (virtual)" : q.Name)).ToList();
        var chosen = await User.ChooseAsync("Qual impressora você quer compartilhar?", options, ct);
        if (chosen is null) return Done(FlowResult.Cancelled, ClosingBasis.None, "Você cancelou. Nada foi alterado.", "Atendimento cancelado.", OverallStatus.NotEvaluated);
        var printer = chosen.Id;

        // 2. O compartilhamento.
        var state = await sharing.GetAsync(printer, ct);
        if (state is null)
            return Done(FlowResult.Inconclusive, ClosingBasis.None, $"Não encontrei a impressora \"{printer}\".", "Impressora não encontrada.", OverallStatus.Inconclusive);

        var shareName = state.ShareName is { Length: > 0 } existing ? existing : SharingAddress.SuggestShareName(printer);
        if (state.Shared)
            Say(events, $"A impressora \"{printer}\" já está compartilhada como \"{shareName}\".");
        else
        {
            shareName = await AskShareNameAsync(shareName, events, ct);
            var record = await actionRunner.RunAsync(new SharePrinterAction(sharing, shareName), new ActionTarget(printer), User, ct);
            AddAction(record);
            events.Report(new ActionFinished(record));
            switch (record.Status)
            {
                case ActionStatus.NotConfirmed:
                    return Done(FlowResult.Cancelled, ClosingBasis.None, "Você preferiu não compartilhar agora. Nada foi alterado.", "Compartilhamento não confirmado.", OverallStatus.NotEvaluated);
                case ActionStatus.Resolved: break;
                default:
                    return Done(FlowResult.NotResolved, ClosingBasis.None, record.Summary, "Não consegui ligar o compartilhamento.", OverallStatus.ProblemConfirmed);
            }
        }

        // 3. O pacote do servidor: uma confirmação com a lista inteira.
        string? password = null;
        var pack = table.ServerPackage.Select(table.Step).ToList();
        var prompt = new ConfirmationPrompt("share-server-pack", "Liberar o compartilhamento na rede",
            "Quer que eu libere o compartilhamento na rede deste computador? Vou fazer, um por um:\n" + string.Join("\n", pack.Select(Bullet))
            + "\nEstes ajustes valem para todos os tipos de rede, inclusive a pública. Cada um tem um \"Ver mais\" explicando o que faz, e dá para desfazer depois em \"Restaurar proteções\".", ActionLevel.N1);
        if (await User.ConfirmAsync(prompt, ct))
        {
            foreach (var step in pack)
            {
                events.Report(new StepExplained($"Aplicando: {step.Name}", step.Note));
                var result = await stepRunner.ApplyAsync(step.Id, ct);
                AddAction(StepRecord(step, result.Applied ? ActionStatus.Resolved : ActionStatus.ExecutionFailed, result.Detail));
                Say(events, result.Applied ? $"Feito: {step.Name}." : $"Não consegui: {step.Name}. {Capitalize(result.Detail)}");
                if (result.Secret is not null) password = result.Secret;
            }
        }
        else Say(events, "Certo, não apliquei esses ajustes. Se a conexão falhar, a janela do outro computador diz o que falta.");

        // 4. O que o técnico leva ao outro computador. O IP e a senha só aparecem na tela: o relatório não os guarda.
        var computer = network.ComputerName;
        var lines = new List<string> { $"Computador: {computer}" };
        if (network.Addresses.Count > 0) lines.Add($"Endereço (IP): {string.Join(" ou ", network.Addresses)}");
        lines.Add($@"Compartilhamento: \\{computer}\{shareName}");
        if (password is not null)
        {
            lines.Add($"Usuário: {SharingStepRunner.SupportAccountName}");
            lines.Add($"Senha: {password}   (aparece só agora: anote ou copie)");
        }
        events.Report(new InfoCard("Dados para conectar o outro computador", lines, string.Join(Environment.NewLine, lines)));

        Timeline.Add(TimelineKind.TechnicalNote, $"Servidor preparado: {computer}, compartilhamento \"{shareName}\".",
            GuidedTimeline.D("type", "share-server", "computer", computer, "share", shareName, "windows", network.WindowsVersion));

        // 5. SEMPRE um teste: antes de conectar o outro computador, a impressora precisa imprimir AQUI. Página de teste se possível;
        //    senão (virtual, recusou ou falhou), a pessoa imprime qualquer coisa.
        var pageSent = false;
        if (catalog.Find(PrinterActionIds.PrintTestPage) is { } testPage)
        {
            var record = await actionRunner.RunAsync(testPage, new ActionTarget(printer), User, ct);
            AddAction(record);
            if (record.Status != ActionStatus.NotConfirmed) events.Report(new ActionFinished(record));
            pageSent = record.Status is ActionStatus.Resolved or ActionStatus.Inconclusive;
        }
        var answer = await User.AskIfResolvedAsync(pageSent
            ? "A página de teste saiu na impressora?"
            : "Faça um teste de impressão aqui (imprima um documento qualquer nessa impressora). Saiu na impressora?", ct);

        var shared = $"A impressora \"{printer}\" está compartilhada como \"{shareName}\".";
        const string next = " Abra a janela do outro computador e escolha \"Conectar a uma impressora compartilhada\".";
        var summary = $"Servidor de impressão preparado: \"{printer}\" compartilhada como \"{shareName}\".";
        return answer switch
        {
            ResolutionAnswer.Worked => Done(FlowResult.Resolved, ClosingBasis.UserAnswer,
                shared + (pageSent ? " Você confirmou que a página de teste saiu." : " Você confirmou que a impressão de teste saiu.") + next, summary, OverallStatus.NoProblemDetected),
            ResolutionAnswer.StillNotWorking => Done(FlowResult.NotResolved, ClosingBasis.UserAnswer,
                shared + " Mas o teste de impressão aqui não saiu: confira a impressora antes de conectar o outro computador.", summary, OverallStatus.ProblemConfirmed),
            _ => Done(FlowResult.Resolved, ClosingBasis.ObjectiveVerification, shared + " Você não conseguiu verificar a impressão." + next, summary, OverallStatus.NoProblemDetected)
        };
    }

    private const string UseSuggestedName = "use";
    private const string TypeOtherName = "other";

    /// <summary>
    /// Sugere o nome do compartilhamento e deixa a pessoa trocá-lo (abre um campo para digitar). Nome que o Windows não aceita pede de novo,
    /// até três vezes; depois fica o sugerido. Cancelar encerra sem alterar nada.
    /// </summary>
    private async Task<string> AskShareNameAsync(string suggested, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        var choice = await User.ChooseAsync($"Vou compartilhar com o nome \"{suggested}\". Quer usar esse nome?",
            [new Choice(UseSuggestedName, "Usar esse nome"), new Choice(TypeOtherName, "Digitar outro nome")], ct);
        if (choice is null)
            throw new StopFlow(Done(FlowResult.Cancelled, ClosingBasis.None, "Você cancelou. Nada foi alterado.", "Atendimento cancelado.", OverallStatus.NotEvaluated));
        if (choice.Id == UseSuggestedName) return suggested;

        for (var tries = 0; tries < 3; tries++)
        {
            var typed = await User.AskTextAsync(new TextPrompt(
                "Digite o nome do compartilhamento (letras, números, espaço, ponto e hífen; até 80 caracteres):", suggested), ct);
            if (typed is null)
                throw new StopFlow(Done(FlowResult.Cancelled, ClosingBasis.None, "Você cancelou. Nada foi alterado.", "Atendimento cancelado.", OverallStatus.NotEvaluated));
            if (SharingAddress.TryShareName(typed, out var name)) return name;
            Say(events, "Esse nome não vale: o Windows não aceita \\ / : * ? \" < > | [ ] ; = , + nem nome terminado em ponto.");
        }
        Say(events, $"Vou usar o nome sugerido: {suggested}.");
        return suggested;
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}

/// <summary>
/// O fluxo do COMPUTADOR QUE VAI IMPRIMIR: pede o endereço do servidor, tenta conectar e segue o ciclo (comando do erro, duas
/// rodadas, depois o pacote), mostrando cada comando com um "Ver mais". Ao conectar, imprime uma página de teste.
/// </summary>
public sealed class GuidedConnectFlow(
    ISharedPrinterNetwork net, INetworkInfo network, KnowledgeTable table, INextStepPolicy policy,
    Func<string, Func<CancellationToken, Task<SharingCredential?>>, ISharingStepRunner> createRunner,
    IActionCatalog catalog, IActionRunner actionRunner, Func<string, string> queueNameFor, IUserInteraction user, TimeProvider? clock = null,
    Func<bool>? isAdministrator = null)
    : SharingFlowBase("printing.share-connect", user, clock)
{
    private SharingCredential? _credential;

    protected override async Task<FlowOutcome> RunCoreAsync(IProgress<GuidedEvent> events, CancellationToken ct)
    {
        Say(events, "Vou conectar este computador a uma impressora compartilhada em outro computador.");

        // 1. O endereço (até três tentativas: errar uma letra não encerra o atendimento).
        SharingTarget? target = null;
        for (var tries = 0; tries < 3 && target is null; tries++)
        {
            var typed = await User.AskTextAsync(new TextPrompt(
                "Qual o nome ou o IP do computador que tem a impressora? (ex.: SERVIDOR ou 192.168.0.10)", "SERVIDOR"), ct);
            if (typed is null) return Done(FlowResult.Cancelled, ClosingBasis.None, "Você cancelou. Nada foi alterado.", "Atendimento cancelado.", OverallStatus.NotEvaluated);
            target = SharingAddress.Parse(typed);
            if (target is null) Say(events, "Esse endereço não parece válido. Use só letras, números, ponto e hífen.");
        }
        if (target is null)
            return Done(FlowResult.NotResolved, ClosingBasis.None, "Não consegui entender o endereço do servidor.", "Endereço do servidor inválido.", OverallStatus.Inconclusive);

        // O nome do servidor entra no relatório (o painel mostra qual servidor atende quais máquinas); o IP, a conta e a senha, nunca.
        Timeline.Add(TimelineKind.TechnicalNote, $"Conexão com o servidor ({(target.IsIp ? "por IP" : "por nome")}).",
            GuidedTimeline.D("type", "connect-context", "target", target.Kind, "server", target.IsIp ? null : target.Server, "windows", network.WindowsVersion));

        // 2. O ciclo.
        var share = target.Share;
        var runner = new ExplainingRunner(this, createRunner(target.Server, AskCredentialAsync), table, events);
        var connector = new Connector(this, target.Server, net, () => share, s => share = s);
        var progress = new SynchronousProgress<ConnectAttempt>(attempt => OnAttempt(attempt, events));
        var loop = new ConnectionLoop(connector, runner, policy, new Approval(this, table, isAdministrator), table.Version, progress);

        ConnectionOutcome outcome;
        try { outcome = await loop.RunAsync(ct); }
        catch (SharingStop stop) { return stop.Outcome; }

        var last = outcome.Attempts[^1];
        var unc = $@"\\{target.Server}\{share}";
        var summary = $"Conexão com a impressora compartilhada: {(outcome.Status == ConnectionStatus.Connected ? "conectou" : "não conectou")} em {outcome.Attempts.Count} tentativa(s).";

        switch (outcome.Status)
        {
            case ConnectionStatus.Declined:
                return Done(FlowResult.NotResolved, ClosingBasis.None, "Você preferiu não aplicar os ajustes. A impressora não foi conectada.", summary, OverallStatus.ProblemConfirmed);
            case ConnectionStatus.Failed:
                var known = last.ErrorCode is { } code ? table.FindError(code)?.Name : null;
                var error = last.ErrorCode is { } c ? $" Último erro: {SharingTimeline.FormatError(c)}{(known is null ? "" : $" ({known})")}." : "";
                return Done(FlowResult.NotResolved, ClosingBasis.None,
                    $"Não consegui conectar depois de {outcome.Attempts.Count} tentativa(s).{error} Os ajustes aplicados continuam valendo: use \"Restaurar proteções\" para desfazê-los.",
                    summary, OverallStatus.ProblemConfirmed);
        }

        // 3. Conectou: SEMPRE um teste para a pessoa fazer. A página de teste deixa ver o papel sair; se ela não puder ser enviada
        //    (ou a pessoa recusar), o teste é manual: imprimir qualquer documento nessa impressora.
        Say(events, "Conectei! A impressora já está instalada neste computador.");
        var pageSent = await SendTestPageAsync(unc, events, ct);
        var answer = await User.AskIfResolvedAsync(pageSent
            ? "A página de teste saiu na impressora?"
            : "Faça um teste de impressão por conta própria (imprima um documento qualquer nessa impressora). Saiu na impressora?", ct);
        return answer switch
        {
            ResolutionAnswer.Worked => Done(FlowResult.Resolved, ClosingBasis.UserAnswer,
                pageSent ? "Você confirmou que a página de teste saiu." : "Você confirmou que a impressão de teste saiu.", summary, OverallStatus.NoProblemDetected),
            ResolutionAnswer.StillNotWorking => Done(FlowResult.NotResolved, ClosingBasis.UserAnswer,
                "A impressora conectou, mas você informou que o teste de impressão não saiu. Procure o suporte.", summary, OverallStatus.ProblemConfirmed),
            _ => Done(FlowResult.Resolved, ClosingBasis.ObjectiveVerification, "A impressora conectou, mas você não conseguiu verificar a impressão.", summary, OverallStatus.NoProblemDetected)
        };
    }

    /// <summary>Tenta enviar a página de teste. true = foi enviada (a pessoa só precisa dizer se saiu); false = não foi possível ou ela recusou.</summary>
    private async Task<bool> SendTestPageAsync(string unc, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        if (catalog.Find(PrinterActionIds.PrintTestPage) is not { } testPage) return false;
        var record = await actionRunner.RunAsync(testPage, new ActionTarget(queueNameFor(unc)), User, ct);
        AddAction(record);
        if (record.Status != ActionStatus.NotConfirmed) events.Report(new ActionFinished(record));
        return record.Status is ActionStatus.Resolved or ActionStatus.Inconclusive;
    }

    /// <summary>Cada tentativa vira uma linha do tempo estruturada (o que o cérebro estuda), uma fala simples e o resultado dos passos.</summary>
    private void OnAttempt(ConnectAttempt attempt, IProgress<GuidedEvent> events)
    {
        var entry = SharingTimeline.ToEntry(Clock.GetUtcNow(), attempt);
        Timeline.Add(entry.Kind, entry.Text, entry.Data);

        // O resultado de cada passo é a conexão que veio logo depois dele (a verificação independente).
        foreach (var id in attempt.Applied)
            SetLastStatus(id, attempt.Connected ? ActionStatus.Resolved : ActionStatus.NotResolved,
                attempt.Connected ? "Depois deste passo a impressora conectou." : "Depois deste passo a conexão continuou falhando.");

        if (attempt.Connected) return;
        var name = attempt.ErrorCode is { } code ? table.FindError(code)?.Name : null;
        var text = attempt.ErrorCode is { } c
            ? $"Tentei conectar e o Windows respondeu com o erro {SharingTimeline.FormatError(c)}{(name is null ? "" : $" ({name})")}."
            : "Tentei conectar e não deu certo.";
        Say(events, text);
    }

    private async Task<SharingCredential?> AskCredentialAsync(CancellationToken ct)
    {
        if (_credential is not null) return _credential;
        var userName = await User.AskTextAsync(new TextPrompt("Qual o usuário da conta de compartilhamento no servidor? (o cartão da janela do servidor mostra)"), ct);
        if (string.IsNullOrWhiteSpace(userName)) return null;
        var secret = await User.AskTextAsync(new TextPrompt("E a senha dessa conta? (ela não aparece na tela nem vai para o relatório)", Secret: true), ct);
        if (string.IsNullOrEmpty(secret)) return null;
        return _credential = new SharingCredential(userName.Trim(), secret);
    }

    private sealed class SharingStop(FlowOutcome outcome) : Exception
    {
        public FlowOutcome Outcome { get; } = outcome;
    }

    /// <summary>A "tentativa": se ainda não sabe a impressora, lista as do servidor (e um erro aqui já é o sinal), depois conecta.</summary>
    private sealed class Connector(
        GuidedConnectFlow flow, string server, ISharedPrinterNetwork net, Func<string?> getShare, Action<string> setShare) : ISharedPrinterConnector
    {
        public async Task<ConnectionResult> TryConnectAsync(CancellationToken ct)
        {
            if (getShare() is null)
            {
                var list = await net.ListPrintersAsync(server, ct);
                if (list.ErrorCode is { } code) return ConnectionResult.Failed(code);
                if (list.Printers.Count == 0)
                    throw new SharingStop(Done(FlowResult.NotResolved, ClosingBasis.None,
                        "Encontrei o computador, mas ele não compartilha nenhuma impressora. Abra a janela dele e escolha \"Compartilhar impressora\".",
                        "O servidor não compartilha impressoras.", OverallStatus.ProblemConfirmed));

                var chosen = list.Printers[0];
                if (list.Printers.Count > 1)
                {
                    var choice = await flow.User.ChooseAsync("Qual impressora compartilhada você quer conectar?", [.. list.Printers.Select(n => new Choice(n, n))], ct);
                    if (choice is null) throw new SharingStop(Done(FlowResult.Cancelled, ClosingBasis.None, "Você cancelou. Nada foi alterado.", "Atendimento cancelado.", OverallStatus.NotEvaluated));
                    chosen = choice.Id;
                }
                setShare(chosen);
            }
            return await net.ConnectAsync($@"\\{server}\{getShare()}", ct);
        }
    }

    /// <summary>Antes de cada passo mostra o título com o "Ver mais"; depois registra o que aconteceu.</summary>
    private sealed class ExplainingRunner(GuidedConnectFlow flow, ISharingStepRunner inner, KnowledgeTable table, IProgress<GuidedEvent> events) : ISharingStepRunner
    {
        public async Task<StepResult> ApplyAsync(string stepId, CancellationToken ct)
        {
            var step = table.Step(stepId);
            events.Report(new StepExplained($"Aplicando: {step.Name}", step.Note));
            var result = await inner.ApplyAsync(stepId, ct);
            if (result.Applied) flow.AddAction(flow.StepRecord(step, ActionStatus.Inconclusive, result.Detail));   // o resultado vem da próxima tentativa
            else
            {
                flow.AddAction(flow.StepRecord(step, ActionStatus.ExecutionFailed, result.Detail));
                Say(events, $"Não consegui aplicar \"{step.Name}\": {result.Detail}");
            }
            return result;
        }
    }

    /// <summary>A confirmação: o erro, e a lista do que vai mudar com o risco de cada coisa.</summary>
    private sealed class Approval(GuidedConnectFlow flow, KnowledgeTable table, Func<bool>? isAdministrator) : IStepApproval
    {
        public Task<bool> ApproveAsync(NextStep step, CancellationToken ct)
        {
            // A primeira tentativa só lê a rede e funciona sem administrador; os ajustes, não. Avisa antes de pedir qualquer confirmação.
            if (isAdministrator is not null && !isAdministrator())
                throw new SharingStop(AdministratorRequired("aplicar esses ajustes (registro, firewall, serviços e contas)"));

            ConfirmationPrompt prompt;
            switch (step)
            {
                case NextStep.Targeted t:
                    var known = table.FindError(t.Error)?.Name;
                    prompt = new ConfirmationPrompt("connect-targeted", "Ajustar este computador",
                        $"Deu o erro {SharingTimeline.FormatError(t.Error)}{(known is null ? "" : $" ({known})")}. Posso aplicar estes ajustes neste computador?\n"
                        + string.Join("\n", t.Steps.Select(s => Bullet(table.Step(s)))), ActionLevel.N1);
                    break;
                case NextStep.Package p:
                    prompt = new ConfirmationPrompt("connect-package", "Aplicar o pacote completo",
                        "Ainda não conectou. Posso aplicar os ajustes que conheço, um por um, tentando conectar depois de cada um? Paro assim que conectar:\n"
                        + string.Join("\n", p.Steps.Select(s => Bullet(table.Step(s)))), ActionLevel.N1);
                    break;
                default: return Task.FromResult(false);
            }
            return flow.User.ConfirmAsync(prompt, ct);
        }
    }

    /// <summary>Entrega o relatório na hora, na mesma thread (Progress&lt;T&gt; poderia embaralhar a ordem).</summary>
    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}

/// <summary>"Restaurar proteções": desfaz, na ordem inversa, o que o diário guardou, depois de uma confirmação com a lista.</summary>
public sealed class GuidedRestoreFlow(
    IUndoJournal journal, ISharingSystem system, KnowledgeTable table, IUserInteraction user, TimeProvider? clock = null,
    Func<bool>? isAdministrator = null, IPrinterSharing? sharing = null)
    : SharingFlowBase("printing.share-restore", user, clock)
{
    protected override async Task<FlowOutcome> RunCoreAsync(IProgress<GuidedEvent> events, CancellationToken ct)
    {
        var entries = journal.Entries.Where(e => e.IsActive).ToList();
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
