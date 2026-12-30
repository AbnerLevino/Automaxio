using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>
/// O fluxo do COMPUTADOR QUE VAI IMPRIMIR: recebe o código de conexão (ou o endereço), sonda sem alterar nada, confere a rede
/// deste computador, tenta conectar e segue o ciclo. O que é problema do servidor só vira orientação.
/// </summary>
public sealed class GuidedConnectFlow(
    ISharedPrinterNetwork net, INetworkInfo network, KnowledgeTable table, Func<ConnectContext, INextStepPolicy> createPolicy,
    Func<string, Func<CancellationToken, Task<SharingCredential?>>, ISharingStepRunner> createRunner,
    IActionCatalog catalog, IActionRunner actionRunner, Func<string, string> queueNameFor, INetworkProbe probe, ISharingSystem windows,
    IUserInteraction user, TimeProvider? clock = null, Func<bool>? isAdministrator = null, TimeSpan? connectTimeout = null)
    : SharingFlowBase("printing.share-connect", user, clock)
{
    private const int SmbPort = 445;
    private const int TimedOut = 0x5B4;   // ERROR_TIMEOUT
    private SharingCredential? _credential;

    private sealed record Server(string Host, string? Share, bool IsIp, ConnectionCode? Code);

    protected override async Task<FlowOutcome> RunCoreAsync(IProgress<GuidedEvent> events, CancellationToken ct)
    {
        Say(events, "Vou conectar este computador a uma impressora compartilhada em outro computador.");
        await StopIfDomainAsync(probe, ct);

        var server = await AskServerAsync(events, ct);
        var mode = server.Code?.Mode ?? await AskModeAsync(ct);

        // O nome do servidor entra no relatório; o IP, a conta e a senha, nunca.
        Timeline.Add(TimelineKind.TechnicalNote, $"Conexão com o servidor ({(server.IsIp ? "por IP" : "por nome")}).",
            GuidedTimeline.D("type", "connect-context", "target", server.IsIp ? "ip" : "name", "server", server.IsIp ? null : server.Host,
                "windows", network.WindowsVersion));

        var (host, context, data) = await ProbeAsync(server, mode, events, ct);
        var runner = new ExplainingRunner(this, createRunner(host, AskCredentialAsync), table, events, ActionStatus.Inconclusive);
        await PrepareNetworkAsync(runner, events, ct);

        var share = server.Share;
        var connector = new Connector(this, host, () => share, s => share = s);
        var progress = new SynchronousProgress<ConnectAttempt>(attempt => OnAttempt(attempt, events));
        var loop = new ConnectionLoop(connector, runner, createPolicy(context), new Approval(this, host, events), table, progress, data);

        ConnectionOutcome outcome;
        try { outcome = await loop.RunAsync(ct); }
        catch (SharingStop stop) { return stop.Outcome; }

        var summary = $"Conexão com a impressora compartilhada: {(outcome.Status == ConnectionStatus.Connected ? "conectou" : "não conectou")} em {outcome.Attempts.Count} tentativa(s).";
        if (outcome.Status != ConnectionStatus.Connected) return NotConnected(outcome, summary);

        // Conectou: SEMPRE um teste para a pessoa fazer.
        Say(events, "Conectei! A impressora já está instalada neste computador.");
        var pageSent = await SendTestPageAsync($@"\\{host}\{share}", events, ct);
        var answer = await User.AskIfResolvedAsync(pageSent
            ? "A página de teste saiu na impressora?"
            : "Faça um teste de impressão por conta própria (imprima um documento qualquer nessa impressora). Saiu na impressora?", ct);
        return answer switch
        {
            ResolutionAnswer.Worked => Done(FlowResult.Resolved, ClosingBasis.UserAnswer,
                pageSent ? "Você confirmou que a página de teste saiu." : "Você confirmou que a impressão de teste saiu.", summary, OverallStatus.NoProblemDetected),
            ResolutionAnswer.StillNotWorking or ResolutionAnswer.PrintedBlankOrWrong or ResolutionAnswer.NothingPrinted => Done(FlowResult.NotResolved, ClosingBasis.UserAnswer,
                "A impressora conectou, mas você informou que o teste de impressão não saiu. Procure o suporte.", summary, OverallStatus.ProblemConfirmed),
            _ => Done(FlowResult.Resolved, ClosingBasis.ObjectiveVerification, "A impressora conectou, mas você não conseguiu verificar a impressão.", summary, OverallStatus.NoProblemDetected)
        };
    }

    private FlowOutcome NotConnected(ConnectionOutcome outcome, string summary)
    {
        var last = outcome.Attempts[^1];
        var name = last.ErrorCode is { } code ? table.FindError(code)?.Name : null;
        var error = last.ErrorCode is { } c ? $" Último erro: {SharingTimeline.FormatError(c)}{(name is null ? "" : $" ({name})")}." : "";
        var changed = outcome.Applied.Count > 0 ? " Os ajustes aplicados continuam valendo: use \"Restaurar proteções\" para desfazê-los." : "";
        var message = outcome.Status switch
        {
            ConnectionStatus.Declined => "Você preferiu não aplicar os ajustes. A impressora não foi conectada.",
            ConnectionStatus.ServerSide => $"Isso se resolve no computador da impressora. {outcome.Reason}{error}{changed}",
            _ => $"Não consegui conectar depois de {outcome.Attempts.Count} tentativa(s). {outcome.Reason}{error}{changed}"
        };
        return Done(FlowResult.NotResolved, ClosingBasis.None, message, summary, OverallStatus.ProblemConfirmed);
    }

    /// <summary>Até três tentativas: errar uma letra não encerra o atendimento.</summary>
    private async Task<Server> AskServerAsync(IProgress<GuidedEvent> events, CancellationToken ct)
    {
        for (var tries = 0; tries < 3; tries++)
        {
            var typed = await User.AskTextAsync(new TextPrompt(
                "Cole o código de conexão que aparece no computador da impressora. Sem o código, digite o nome ou o IP dele.", "AMX1:… ou SERVIDOR"), ct)
                ?? throw new StopFlow(Done(FlowResult.Cancelled, ClosingBasis.None, "Você cancelou. Nada foi alterado.", "Atendimento cancelado.", OverallStatus.NotEvaluated));

            if (ConnectionCode.LooksLikeCode(typed))
            {
                if (ConnectionCode.TryDecode(typed, table) is { } code) return new Server(code.Computer, code.Share, false, code);
                Say(events, "Esse código está incompleto ou é de outra versão. Copie de novo no computador da impressora, ou digite o nome dele.");
            }
            else if (SharingAddress.Parse(typed) is { } target) return new Server(target.Server, target.Share, target.IsIp, null);
            else Say(events, "Esse endereço não parece válido. Use só letras, números, ponto e hífen.");
        }
        throw new StopFlow(Done(FlowResult.NotResolved, ClosingBasis.None, "Não consegui entender o endereço do servidor.",
            "Endereço do servidor inválido.", OverallStatus.Inconclusive));
    }

    private async Task<ServerMode> AskModeAsync(CancellationToken ct)
    {
        var choice = await User.ChooseAsync("Como o computador da impressora foi preparado?",
        [
            new Choice(ServerModes.Id(ServerMode.Account), "Com conta de impressão (ele mostrou uma senha)"),
            new Choice(ServerModes.Id(ServerMode.NoPassword), "Sem senha"),
            new Choice(ServerModes.Id(ServerMode.Unknown), "Não sei")
        ], ct) ?? throw new StopFlow(Done(FlowResult.Cancelled, ClosingBasis.None, "Você cancelou. Nada foi alterado.", "Atendimento cancelado.", OverallStatus.NotEvaluated));
        return ServerModes.Parse(choice.Id);
    }

    /// <summary>Sondagem: nada é alterado. Devolve o endereço a usar, o contexto da decisão e o que vai para o relatório (sem IP).</summary>
    private async Task<(string Host, ConnectContext Context, IReadOnlyDictionary<string, string> Data)> ProbeAsync(
        Server server, ServerMode mode, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        var host = server.Host;
        var resolves = server.IsIp || await probe.NameResolvesAsync(host, ct);
        var usedIp = false;
        if (!resolves && server.Code?.Addresses is [var address, ..]) { host = address; usedIp = true; }

        var open = await probe.PortOpenAsync(host, SmbPort, ct);
        while (!open)
        {
            var choice = await User.ChooseAsync(
                "O computador da impressora não está aceitando conexões. Confira se a janela dele terminou o preparo.",
                [new Choice("retry", "Verificar de novo"), new Choice("anyway", "Tentar mesmo assim"), new Choice("cancel", "Cancelar")], ct);
            if (choice?.Id == "anyway") break;
            if (choice?.Id != "retry")
                throw new StopFlow(Done(FlowResult.NotResolved, ClosingBasis.None,
                    "O computador da impressora não respondeu. Nada foi alterado neste computador.", "Servidor não respondeu.", OverallStatus.ProblemConfirmed));
            open = await probe.PortOpenAsync(host, SmbPort, ct);
        }

        var client = probe.Windows();
        var serverInfo = server.Code is { } code ? new WindowsInfo(code.Build, code.Edition) : null;
        var data = GuidedTimeline.D("mode", ServerModes.Id(mode), "clientBuild", client.Build.ToString(), "clientEdition", client.Edition,
            "serverBuild", serverInfo?.Build.ToString(), "serverEdition", serverInfo?.Edition,
            "nameResolves", resolves ? "true" : "false", "port445", open ? "true" : "false");
        var note = new Dictionary<string, string>(data) { ["type"] = "connect-probe", ["usedIp"] = usedIp ? "true" : "false", ["notebook"] = probe.IsNotebook() ? "true" : "false" };
        Timeline.Add(TimelineKind.TechnicalNote, $"Sondagem: nome {(resolves ? "resolve" : "não resolve")}, porta 445 {(open ? "responde" : "não responde")}.", note);

        return (host, new ConnectContext(mode, resolves, open, client, serverInfo, server.Code?.Applied.ToHashSet(StringComparer.Ordinal)), data);
    }

    /// <summary>K0: a rede deste computador é conferida e, se preciso, ligada antes de tentar. Recusar não encerra.</summary>
    private async Task PrepareNetworkAsync(ISharingStepRunner runner, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        var missing = table.Groups.Where(g => g is { Side: "client", Always: true })
            .SelectMany(g => g.Steps)
            .Where(id => !SharingStepRunner.IsNetworkStepActive(windows, id))
            .ToList();
        if (missing.Count == 0) return;
        if (isAdministrator is not null && !isAdministrator())
        {
            Say(events, "A rede deste computador não está toda liberada, mas sem ser administrador não consigo ligar. Vou tentar conectar assim mesmo.");
            return;
        }

        var prompt = new ConfirmationPrompt("connect-network", "Liberar a rede deste computador",
            "Antes de conectar, quer que eu ligue neste computador:\n" + string.Join("\n", missing.Select(id => Bullet(table.Step(id))))
            + "\nVale para todos os tipos de rede, inclusive a pública."
            + (probe.IsNotebook() ? " ATENÇÃO: este é um notebook, e as portas continuam abertas quando ele estiver em outra rede." : "")
            + " Dá para desfazer depois em \"Restaurar proteções\".", ActionLevel.N1);
        if (!await User.ConfirmAsync(prompt, ct)) return;
        var result = await GroupRunner.ApplyAsync(runner, table, missing, ct);
        foreach (var id in result.Applied) SetLastStatus(id, ActionStatus.Resolved, "Ligado e conferido neste computador.");
    }

    /// <summary>Tenta enviar a página de teste. true = foi enviada; false = não foi possível ou a pessoa recusou.</summary>
    private async Task<bool> SendTestPageAsync(string unc, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        if (catalog.Find(PrinterActionIds.PrintTestPage) is not { } testPage) return false;
        var record = await actionRunner.RunAsync(testPage, new ActionTarget(queueNameFor(unc)), User, ct);
        AddAction(record);
        if (record.Status != ActionStatus.NotConfirmed) events.Report(new ActionFinished(record));
        return record.Status is ActionStatus.Resolved or ActionStatus.Inconclusive;
    }

    /// <summary>Cada tentativa vira uma linha do tempo estruturada, uma fala simples e o resultado dos passos.</summary>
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
        Say(events, attempt.ErrorCode is { } c
            ? $"Tentei conectar e o Windows respondeu com o erro {SharingTimeline.FormatError(c)}{(name is null ? "" : $" ({name})")}."
            : "Tentei conectar e não deu certo.");
    }

    /// <summary>A conta é sempre a mesma: só a senha precisa ser digitada.</summary>
    private async Task<SharingCredential?> AskCredentialAsync(CancellationToken ct)
    {
        if (_credential is not null) return _credential;
        var secret = await User.AskTextAsync(new TextPrompt(
            $"Qual a senha da conta {SharingStepRunner.SupportAccountName}? Ela aparece no computador da impressora (não vai para o relatório).", Secret: true), ct);
        return string.IsNullOrEmpty(secret) ? null : _credential = new SharingCredential(SharingStepRunner.SupportAccountName, secret);
    }

    private sealed class SharingStop(FlowOutcome outcome) : Exception
    {
        public FlowOutcome Outcome { get; } = outcome;
    }

    /// <summary>A "tentativa": se ainda não sabe a impressora, lista as do servidor (um erro aqui já é o sinal), depois conecta.</summary>
    private sealed class Connector(GuidedConnectFlow flow, string server, Func<string?> getShare, Action<string> setShare) : ISharedPrinterConnector
    {
        public async Task<ConnectionResult> TryConnectAsync(CancellationToken ct)
        {
            var limit = flow.ConnectLimit;
            if (getShare() is null)
            {
                ShareListResult list;
                try { list = await flow.Network.ListPrintersAsync(server, ct).WaitAsync(limit, ct); }
                catch (TimeoutException) { return ConnectionResult.Failed(TimedOut); }
                if (list.ErrorCode is { } code) return ConnectionResult.Failed(code);
                if (list.Printers.Count == 0)
                    throw new SharingStop(Done(FlowResult.NotResolved, ClosingBasis.None,
                        "Encontrei o computador, mas ele não compartilha nenhuma impressora. Abra a janela dele e escolha \"Compartilhar impressora\".",
                        "O servidor não compartilha impressoras.", OverallStatus.ProblemConfirmed));

                var chosen = list.Printers[0];
                if (list.Printers.Count > 1)
                    chosen = (await flow.User.ChooseAsync("Qual impressora compartilhada você quer conectar?", [.. list.Printers.Select(n => new Choice(n, n))], ct))?.Id
                        ?? throw new SharingStop(Done(FlowResult.Cancelled, ClosingBasis.None, "Você cancelou.", "Atendimento cancelado.", OverallStatus.NotEvaluated));
                setShare(chosen);
            }

            // A chamada do Windows não aceita cancelamento: depois do limite ela segue por trás, e o fluxo deixa de esperar.
            try { return await flow.Network.ConnectAsync($@"\\{server}\{getShare()}", ct).WaitAsync(limit, ct); }
            catch (TimeoutException) { return ConnectionResult.Failed(TimedOut); }
        }
    }

    private ISharedPrinterNetwork Network => net;
    private TimeSpan ConnectLimit => connectTimeout ?? TimeSpan.FromSeconds(90);

    /// <summary>As perguntas do ciclo: aprovar os passos, ou esperar o técnico arrumar o servidor.</summary>
    private sealed class Approval(GuidedConnectFlow flow, string server, IProgress<GuidedEvent> events) : IStepApproval
    {
        public Task<bool> ApproveAsync(NextStep step, CancellationToken ct)
        {
            // A primeira tentativa só lê a rede e funciona sem administrador; os ajustes, não.
            flow.RequireAdministrator();
            var (id, title, intro, groups) = step switch
            {
                NextStep.Targeted t => ("connect-targeted", "Ajustar este computador",
                    $"Deu o erro {SharingTimeline.FormatError(t.Error)}{flow.ErrorName(t.Error)}. Posso aplicar estes ajustes neste computador?", t.Groups),
                NextStep.Package p => ("connect-package", "Aplicar o que falta",
                    "Ainda não conectou. Posso aplicar os ajustes que faltam, tentando conectar depois de cada grupo? Paro assim que conectar:", p.Groups),
                _ => throw new InvalidOperationException("Passo sem aprovação.")
            };
            var steps = groups.SelectMany(g => g.Steps).ToList();
            var guest = steps.Contains("printing.share.insecure-guest-on")
                ? "\nSem desativar estas proteções o Windows vai barrar o compartilhamento entre as máquinas. A alternativa, que não desliga nada aqui, é preparar o computador da impressora com conta de impressão."
                : "";
            return flow.User.ConfirmAsync(new ConfirmationPrompt(id, title,
                intro + "\n" + string.Join("\n", steps.Select(s => Bullet(flow.StepOf(s)))) + guest, ActionLevel.N1), ct);
        }

        public async Task<bool> RetryAfterServerFixAsync(NextStep.ServerSide step, CancellationToken ct)
        {
            Say(events, $"Isso se resolve no computador da impressora ({server}). {step.Guidance}");
            var choice = await flow.User.ChooseAsync("Quando tiver resolvido lá, o que faço?",
                [new Choice("retry", "Tentar de novo"), new Choice("stop", "Encerrar")], ct);
            return choice?.Id == "retry";
        }
    }

    private void RequireAdministrator()
    {
        if (isAdministrator is not null && !isAdministrator())
            throw new SharingStop(AdministratorRequired("aplicar esses ajustes (registro, firewall, serviços e contas)"));
    }

    private SharingStep StepOf(string id) => table.Step(id);
    private string ErrorName(int code) => table.FindError(code) is { } known ? $" ({known.Name})" : "";

    /// <summary>Entrega o relatório na hora, na mesma thread (Progress&lt;T&gt; poderia embaralhar a ordem).</summary>
    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
