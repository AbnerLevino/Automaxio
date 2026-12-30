using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing.Sharing;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// O fluxo guiado do botão "Impressora não imprime": investiga (só lê), pergunta qual impressora quando há
/// dúvida, mostra a causa, corrige com a confirmação do usuário, confere de novo, oferece a página de teste e
/// fecha com a opinião do usuário. Tudo que a tela precisa chega como <see cref="GuidedEvent"/>; tudo que
/// depende do usuário passa por <see cref="IUserInteraction"/>.
/// <para>Quem age é a automação: o usuário só confirma. O que ela não corrige vai para o suporte; só um erro do
/// próprio equipamento (papel atolado...) é pedido a uma pessoa.</para>
/// <para>Garantias: nada é alterado sem confirmação; "resolvido" só sai da resposta do usuário ou de uma leitura
/// objetiva (e o relatório diz qual das duas); cancelar a qualquer momento não altera nada; sempre devolve um relatório.</para>
/// <para>Limite desta versão: trata UMA causa por execução (a principal). Se outra aparecer depois, o fechamento avisa.</para>
/// </summary>
public sealed class GuidedNotPrintingFlow(
    NotPrintingScenario scenario,
    IActionCatalog catalog,
    IActionRunner runner,
    IUserInteraction user,
    TimeProvider? clock = null,
    TimeSpan? collectTimeout = null,
    InstalledPrinterTools? installed = null) : IGuidedFlow
{
    private static readonly TimeSpan DefaultCollectTimeout = TimeSpan.FromSeconds(30);
    private const string Headline = "Sintoma investigado: impressora não está imprimindo.";

    /// <summary>O estado dado às impressoras que a pessoa não marcou para analisar (a tela as reconhece por ele).</summary>
    public const string NotAnalysedText = "não avaliada";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly TimeSpan _collectTimeout = collectTimeout ?? DefaultCollectTimeout;
    private readonly GuidedTimeline _timeline = new(clock ?? TimeProvider.System);

    // O estado da execução em andamento: o relatório parcial (rascunho ou abandono) é montado a partir dele.
    private readonly Guid _reportId = Guid.NewGuid();
    private readonly List<ActionRecord> _actions = [];
    private DateTimeOffset? _started;
    private (PrintingSnapshot Snapshot, ScenarioAnalysis Analysis)? _last;

    /// <summary>Toda pergunta ao usuário passa por aqui, para a pergunta e a resposta irem para a linha do tempo.</summary>
    private IUserInteraction User => _timeline.Wrap(user);

    /// <summary>Identidade deste atendimento (vai no relatório final e no parcial).</summary>
    public Guid ReportId => _reportId;

    /// <summary>Quais impressoras entram na análise: o padrão do cenário (só até a pessoa escolher) ou as que ela marcou, uma ou várias.</summary>
    private sealed record PrinterScope(IReadOnlyList<string>? Selected = null)
    {
        public static PrinterScope Default { get; } = new();
    }

    /// <summary>As perguntas e frases do fechamento humano: uma para "voltou a imprimir?", outra para "a página saiu?".</summary>
    private sealed record ClosingTexts(string Question, string Worked, string StillBroken)
    {
        public static ClosingTexts Printing { get; } = new(
            "Faça um teste de impressão agora (imprima um documento qualquer). A impressão voltou a funcionar?",
            "Você confirmou que a impressão voltou a funcionar.",
            "Você informou que a impressão continua sem funcionar. Procure o suporte.");

        public static ClosingTexts TestPage { get; } = new(
            "A página de teste saiu na impressora?",
            "Você confirmou que a página de teste saiu.",
            "Você informou que a página de teste não saiu. Procure o suporte.");
    }

    public async Task<DiagnosticReport> RunAsync(IProgress<GuidedEvent> events, CancellationToken cancellationToken = default)
    {
        var started = _clock.GetUtcNow();
        lock (_actions) _started = started;
        var actions = _actions;
        events = _timeline.Wrap(events);
        try
        {
            return await RunCoreAsync(started, events, actions, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Failure(started, actions, ExecutionStatus.Cancelled, "O diagnóstico foi cancelado antes de terminar.", "Cancelado pelo solicitante.");
        }
        catch (TimeoutException)
        {
            return Failure(started, actions, ExecutionStatus.TimedOut, "As verificações excederam o tempo limite e foram interrompidas.",
                $"Tempo limite de {_collectTimeout.TotalSeconds:0.#} s excedido.");
        }
        catch (UnauthorizedAccessException ex)
        {
            return Failure(started, actions, ExecutionStatus.PermissionDenied, "Sem permissão para coletar os dados necessários.", Describe(ex));
        }
        catch (Exception ex)
        {
            return Failure(started, actions, ExecutionStatus.Failed, "Ocorreu uma falha técnica durante o diagnóstico.", Describe(ex));
        }
    }

    private async Task<DiagnosticReport> RunCoreAsync(
        DateTimeOffset started, IProgress<GuidedEvent> events, List<ActionRecord> actions, CancellationToken ct)
    {
        Say(events, "Vou olhar o que está acontecendo. Por enquanto só observo: não mudo nada no seu computador.");

        // 1. SEMPRE pergunta quais impressoras analisar, mesmo com uma só, e ANTES das verificações: a lista traz todas as filas
        //    do computador (as virtuais marcadas como tal) com o que as identifica, a porta e o modelo que o USB mostra. O motor
        //    não sabe qual é a do usuário, e o padrão do Windows não prova isso.
        var scope = PrinterScope.Default;
        var listed = await ListPrintersAsync(events, ct);
        if (listed.Count > 0)
        {
            var options = listed.OrderBy(p => p.IsVirtual).Select(p => p.ToChoice()).ToList();
            var chosen = await User.ChooseManyAsync("Quais impressoras você quer que eu analise? Marque uma ou mais.", options, ct);
            if (chosen is null or { Count: 0 })
                return CancelledBeforeChecks(started, actions, events);

            scope = new PrinterScope(Selected: [.. chosen.Select(c => c.Id)]);
            Say(events, $"Certo, vou analisar: {string.Join(", ", chosen.Select(c => listed.First(p => p.Name == c.Id) is { IsVirtual: true } v ? $"{v.Name} (virtual)" : c.Id))}.");
        }

        // 1b. Agora sim, as verificações; a escolha decide o alvo da análise (o relatório parcial já enxerga SÓ as impressoras marcadas).
        var (snapshot, analysis) = await AnalyzeAsync(events, scope, ct);
        PublishPrinterStates(events, snapshot, analysis);
        PublishRanking(events, analysis);

        // 2. Sem causa: o motor não finge que está tudo bem. A página de teste deixa o usuário conferir com os próprios olhos.
        if (analysis.Primary is not { } primary)
        {
            const string message = "Não encontrei nenhum problema no que verifiquei. Isso não garante que a impressão esteja funcionando: se continuar sem imprimir, procure o suporte.";
            events.Report(new NoCauseFound(message));
            var closingNoCause = await OfferTestPageAsync(
                SoleTarget(snapshot, analysis, scope), FlowResult.Inconclusive, actions, events, ct)
                ?? new FlowClosing(FlowResult.Inconclusive, ClosingBasis.None, message);
            return Finish(started, actions, analysis, snapshot, closingNoCause, events);
        }

        events.Report(new CauseFound(primary.Code, primary.Title, primary.Description, primary.Guidance, primary.PrinterName, primary.CandidateActionId));

        // 3. Quem age é a automação, não o usuário:
        //    - correção disponível: pipeline (confirma, executa, verifica, confere de novo);
        //    - só uma pessoa diante do equipamento resolve (papel atolado, tampa aberta): pede e reverifica;
        //    - o resto é técnico: assume o problema e entrega o relatório ao suporte.
        var action = primary.CandidateActionId is { } id ? catalog.Find(id) : null;
        var closing = action is not null
            ? await FixAsync(action, primary, scope, actions, events, ct)
            : NeedsPersonAtEquipment(primary)
                ? await GuideAsync(primary, scope, actions, events, ct)
                : HandOffToSupport(primary, events);

        return Finish(started, actions, analysis, snapshot, closing, events);
    }

    // ---------- caminho da correção ----------

    private async Task<FlowClosing> FixAsync(
        IRemediationAction action, ProbableCause cause, PrinterScope scope,
        List<ActionRecord> actions, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        Say(events, "Sei como resolver isso.");

        // Depois do "sim" do usuário, a tela já mostra que a impressora está sendo corrigida.
        var confirmation = new AnnounceOnConfirm(User, () =>
        {
            if (cause.PrinterName is { } name)
                events.Report(new PrinterStateChanged(name, PrinterCardState.Unknown, "corrigindo…"));
            Say(events, "Certo, vou fazer isso agora.");
        });

        var target = new ActionTarget(cause.PrinterName);
        var record = await runner.RunAsync(action, target, confirmation, ct);
        lock (actions) actions.Add(record);
        if (!Executed(record)) events.Report(new ActionFinished(record));   // o resultado de uma ação executada só é dito depois da conferência

        // Aprovação do administrador recusada: nada mudou. Oferece tentar de novo, sem repetir a pergunta já respondida.
        while (record.Status == ActionStatus.ElevationDenied && await User.ConfirmAsync(RetryElevation, ct))
        {
            record = await runner.RunAsync(action, target, AlreadyConfirmed.Instance, ct);
            lock (actions) actions.Add(record);
            if (!Executed(record)) events.Report(new ActionFinished(record));
        }

        switch (record.Status)
        {
            case ActionStatus.NotConfirmed:
                // Voltou ao que era: o cartão mostra o problema de novo.
                if (cause.PrinterName is { } declined)
                    events.Report(new PrinterStateChanged(declined, PrinterCardState.Problem, ShortLabel(cause)));
                return new FlowClosing(FlowResult.NotResolved, ClosingBasis.None, "Você preferiu não corrigir agora. O problema continua e nada foi alterado.");
            case ActionStatus.PreconditionFailed:
                return new FlowClosing(FlowResult.Inconclusive, ClosingBasis.None, record.Summary);
            case ActionStatus.ElevationDenied or ActionStatus.ExecutionFailed:
                if (cause.PrinterName is { } failed)
                    events.Report(new PrinterStateChanged(failed, PrinterCardState.Problem, ShortLabel(cause)));
                return new FlowClosing(FlowResult.NotResolved, ClosingBasis.None, record.Summary);
        }

        // A ação rodou. O usuário vê a conferência acontecer: as sete verificações rodam de novo e os cartões mudam.
        if (Executed(record)) events.Report(new ActionApplied(record.ActionId, record.PrinterName));
        Say(events, "Vou conferir de novo para ter certeza.");
        var (snapshot, analysis) = await AnalyzeAsync(events, scope, ct);
        PublishPrinterStates(events, snapshot, analysis);
        PublishRanking(events, analysis);
        events.Report(new ActionFinished(record));   // agora sim: o resultado, depois de conferido

        var objective = record.Status switch
        {
            ActionStatus.Resolved => FlowResult.Resolved,
            ActionStatus.NotResolved => FlowResult.NotResolved,
            _ => FlowResult.Inconclusive
        };

        // Driver instalado e conferido: o cartão "Sua impressora está no Windows" (nome, padrão e a página de teste nele).
        if (installed is not null && record.Status == ActionStatus.Resolved
            && Drivers.DriverCatalog.Default.FindByAction(record.ActionId) is { } model)
        {
            // Depois de cada "Salvar" que mudou o Windows, as verificações rodam de novo: o quadro nunca fica com causas velhas
            // (ex.: "a padrão é virtual" com a impressora já marcada como padrão no cartão).
            async Task RecheckAsync()
            {
                var (again, againAnalysis) = await AnalyzeAsync(events, scope, ct);
                PublishPrinterStates(events, again, againAnalysis);
                PublishRanking(events, againAnalysis);
            }
            var review = await new InstalledPrinterReview(installed, catalog, runner).RunAsync(model, User, actions, events, ct, RecheckAsync);
            return await CloseWithUserAsync(objective, review.TestPage is null ? ClosingTexts.Printing : ClosingTexts.TestPage, ct);
        }

        // Toda correção que rodou termina oferecendo a página de teste ("Deseja imprimir uma página teste?"), qualquer que seja
        // a conferência: ver o papel sair (ou não sair) é o que fecha a dúvida, sem a pessoa ter de achar um documento para imprimir.
        if (await OfferTestPageAsync(cause.PrinterName, objective, actions, events, ct) is { } viaTestPage)
            return viaTestPage;

        return await CloseWithUserAsync(objective, ClosingTexts.Printing, ct);
    }

    /// <summary>A ação chegou a ser executada (houve efeito a conferir), em vez de parar na pré-condição, na recusa ou na falha.</summary>
    private static bool Executed(ActionRecord record) =>
        record.Status is ActionStatus.Resolved or ActionStatus.NotResolved or ActionStatus.Inconclusive;

    // ---------- página de teste ----------

    /// <summary>
    /// Oferece a página de teste (se a ação existe e a impressora é uma só). Devolve o fechamento quando a página
    /// foi enviada e o usuário respondeu; null quando não houve página (recusou, indisponível ou falhou).
    /// </summary>
    private async Task<FlowClosing?> OfferTestPageAsync(
        string? printer, FlowResult objective,
        List<ActionRecord> actions, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        if (catalog.Find(PrinterActionIds.PrintTestPage) is not { } testPage) return null;

        // Nem toda correção tem uma impressora certa (reiniciar o serviço de impressão vale para todas): o teste vai para uma das
        // que a pessoa marcou, a física; se são várias, ela escolhe. Só não há página de teste quando nenhuma é física.
        printer ??= await ChooseTestPrinterAsync(ct);
        if (printer is null) return null;

        var record = await runner.RunAsync(testPage, new ActionTarget(printer), User, ct);
        lock (actions) actions.Add(record);
        if (record.Status == ActionStatus.NotConfirmed) return null;   // não quis: sem fala sobre "ação não confirmada"

        events.Report(new ActionFinished(record));
        if (record.Status is not (ActionStatus.Resolved or ActionStatus.Inconclusive)) return null;

        return await CloseWithUserAsync(objective, ClosingTexts.TestPage, ct);
    }

    /// <summary>
    /// Entre as impressoras avaliadas, a física que vai receber a página de teste: a única, ou a que a pessoa escolher. Se nenhuma
    /// das marcadas é uma fila física (ex.: ela marcou a impressora USB que ainda não tinha fila e a correção acabou de criá-la),
    /// valem as filas físicas que existem AGORA, na última leitura. Null = nenhuma física (ou ela cancelou).
    /// </summary>
    private async Task<string?> ChooseTestPrinterAsync(CancellationToken ct)
    {
        if (_last is not { } last) return null;
        var physical = last.Analysis.TargetPrinters.Where(n => IsPhysical(last.Snapshot, n)).ToList();
        if (physical.Count == 0)
            physical = (last.Snapshot.PrinterState.Facts ?? []).Select(a => a.Printer.Name).Where(n => IsPhysical(last.Snapshot, n)).ToList();
        if (physical.Count <= 1) return physical.FirstOrDefault();

        var choice = await User.ChooseAsync("Em qual impressora você quer imprimir a página de teste?", [.. physical.Select(n => new Choice(n, n))], ct);
        return choice?.Id;
    }

    /// <summary>Com várias impressoras avaliadas, a página de teste só é oferecida se exatamente UMA delas é física (virtual não imprime papel).</summary>
    private static string? SoleTarget(PrintingSnapshot snapshot, ScenarioAnalysis analysis, PrinterScope scope)
    {
        if (scope.Selected is { Count: 1 } one) return one[0];
        var physicalTargets = analysis.TargetPrinters.Where(n => IsPhysical(snapshot, n)).ToList();
        return physicalTargets.Count == 1 ? physicalTargets[0] : null;
    }

    // ---------- caminho do suporte ----------

    /// <summary>
    /// Só uma pessoa diante do equipamento resolve: erro que o próprio equipamento reporta (papel, tampa...)
    /// e que a automação não tem como corrigir. Qualquer causa com correção conhecida ou técnica NÃO entra aqui:
    /// o usuário não deve receber tarefa técnica.
    /// </summary>
    private static bool NeedsPersonAtEquipment(ProbableCause cause) =>
        cause.CandidateActionId is null && cause.Code == CauseCodes.EquipmentError;

    /// <summary>A automação descobriu o problema mas não corrige sozinha: assume e deixa o relatório para o suporte.</summary>
    private static FlowClosing HandOffToSupport(ProbableCause cause, IProgress<GuidedEvent> events)
    {
        var message = $"Encontrei o problema: {CauseWording.Plain(cause.Code, cause.PrinterName, cause.Description)} " +
                      "Ainda não consigo resolver isso por aqui. Procure o suporte; os detalhes ficam registrados no relatório.";
        Say(events, message);
        return new FlowClosing(FlowResult.NotResolved, ClosingBasis.None, message);
    }

    // ---------- caminho do equipamento (uma pessoa precisa olhar a impressora) ----------

    private async Task<FlowClosing> GuideAsync(
        ProbableCause cause, PrinterScope scope, List<ActionRecord> actions, IProgress<GuidedEvent> events, CancellationToken ct)
    {
        while (true)
        {
            var reply = await User.RequestPhysicalActionAsync(CauseWording.AtTheEquipment(cause.PrinterName, cause.Description), ct);
            if (reply == PhysicalActionReply.Cancel)
                return new FlowClosing(FlowResult.Cancelled, ClosingBasis.None, "Você cancelou. Nada foi alterado.");
            if (reply == PhysicalActionReply.Skipped)
                return new FlowClosing(FlowResult.NotResolved, ClosingBasis.None, "Você não fez isso agora. O problema continua.");

            Say(events, "Obrigado. Vou conferir de novo.");
            var (snapshot, analysis) = await AnalyzeAsync(events, scope, ct);
            // A nova rodada reenvia as impressoras no estado inicial: os cartões precisam do estado atualizado.
            PublishPrinterStates(events, snapshot, analysis);
            PublishRanking(events, analysis);

            if (analysis.Primary is { } now)
            {
                if (now.Code == cause.Code && SamePrinter(now.PrinterName, cause.PrinterName))
                {
                    Say(events, "O problema ainda está aí.");
                    continue;
                }

                events.Report(new CauseFound(now.Code, now.Title, now.Description, now.Guidance, now.PrinterName, now.CandidateActionId));
                return new FlowClosing(FlowResult.NotResolved, ClosingBasis.ObjectiveVerification,
                    $"O problema anterior não aparece mais, mas encontrei outro: {CauseWording.Plain(now.Code, now.PrinterName, now.Description)} Comece um novo atendimento para tratar disso.");
            }

            if (await OfferTestPageAsync(cause.PrinterName, FlowResult.Resolved, actions, events, ct) is { } viaTestPage)
                return viaTestPage;
            return await CloseWithUserAsync(FlowResult.Resolved, ClosingTexts.Printing, ct);
        }
    }

    // ---------- fechamento humano ----------

    private async Task<FlowClosing> CloseWithUserAsync(FlowResult objective, ClosingTexts texts, CancellationToken ct)
    {
        var answer = await User.AskIfResolvedAsync(texts.Question, ct);
        return answer switch
        {
            ResolutionAnswer.Worked => new FlowClosing(FlowResult.Resolved, ClosingBasis.UserAnswer, texts.Worked),
            ResolutionAnswer.StillNotWorking => new FlowClosing(FlowResult.NotResolved, ClosingBasis.UserAnswer, texts.StillBroken),
            ResolutionAnswer.PrintedBlankOrWrong => new FlowClosing(FlowResult.NotResolved, ClosingBasis.UserAnswer,
                "Você informou que a página de teste saiu em branco ou errada. Procure o suporte."),
            ResolutionAnswer.NothingPrinted => new FlowClosing(FlowResult.NotResolved, ClosingBasis.UserAnswer,
                "Você informou que a página de teste não saiu (nem avançou papel). Procure o suporte."),
            _ => new FlowClosing(objective, ClosingBasis.ObjectiveVerification, objective switch
            {
                FlowResult.Resolved => "Você não conseguiu verificar. Pelo que o computador mostra, o problema foi resolvido.",
                FlowResult.NotResolved => "Você não conseguiu verificar. Pelo que o computador mostra, o problema continua.",
                _ => "Você não conseguiu verificar, e o computador também não permite confirmar o resultado."
            })
        };
    }

    // ---------- apoio ----------

    private async Task<(PrintingSnapshot Snapshot, ScenarioAnalysis Analysis)> AnalyzeAsync(
        IProgress<GuidedEvent> events, PrinterScope scope, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_collectTimeout);
        try
        {
            var (snapshot, analysis) = await scenario.AnalyzeAsync(new NarrationProgress(events), timeout.Token, events);
            var narrowed = (snapshot, Narrow(snapshot, analysis, scope));
            lock (_actions) _last = narrowed;
            return narrowed;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }

    /// <summary>A leitura leve que antecede a escolha (mesmo limite de tempo das verificações).</summary>
    private async Task<IReadOnlyList<ListedPrinter>> ListPrintersAsync(IProgress<GuidedEvent> events, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_collectTimeout);
        try
        {
            return await scenario.ListPrintersAsync(new NarrationProgress(events), events, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }

    private static ScenarioAnalysis Narrow(PrintingSnapshot snapshot, ScenarioAnalysis analysis, PrinterScope scope) =>
        scope.Selected is { } selected ? CauseAnalyzer.Analyze(snapshot, selected) : analysis;

    private static bool IsPhysical(PrintingSnapshot snapshot, string name) =>
        snapshot.PrinterState.Facts?.Any(a => !a.IsVirtual && string.Equals(a.Printer.Name, name, StringComparison.OrdinalIgnoreCase)) == true;

    private static bool SamePrinter(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Atualiza os cartões depois do cruzamento. Quem não foi avaliada fica "desconhecida", não "ok".</summary>
    private static void PublishPrinterStates(IProgress<GuidedEvent> events, PrintingSnapshot snapshot, ScenarioAnalysis analysis)
    {
        var spoolerDown = analysis.Causes.Any(c => c.Code == CauseCodes.SpoolerNotRunning);
        foreach (var a in snapshot.PrinterState.Facts ?? [])
        {
            var name = a.Printer.Name;
            if (!analysis.TargetPrinters.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                events.Report(new PrinterStateChanged(name, PrinterCardState.Unknown, NotAnalysedText));
                continue;
            }

            var cause = analysis.Causes.FirstOrDefault(c => c.IsBlocking && SamePrinter(c.PrinterName, name));
            if (cause is not null)
                events.Report(new PrinterStateChanged(name, PrinterCardState.Problem, ShortLabel(cause)));
            else if (spoolerDown)
                events.Report(new PrinterStateChanged(name, PrinterCardState.Problem, "serviço de impressão parado"));
            else
                events.Report(new PrinterStateChanged(name, PrinterCardState.Ok, "nada encontrado"));
        }
    }

    /// <summary>
    /// Diz à tela todas as causas desta rodada, em ordem, e qual é a ativa (a principal, a que o fluxo trata). O tratamento
    /// segue a mesma regra do fluxo: ação conhecida = o programa corrige; erro do equipamento = uma pessoa; o resto = suporte.
    /// </summary>
    private void PublishRanking(IProgress<GuidedEvent> events, ScenarioAnalysis analysis)
    {
        var primary = analysis.Primary;
        events.Report(new CausesRanked([.. analysis.Causes.Select(c => new RankedCause(
            c.Code, c.Title, c.Description, c.PrinterName, c.CandidateActionId, TreatmentOf(c), StepKeyOf(c.Code),
            c.IsBlocking, IsActive: ReferenceEquals(c, primary)))]));
    }

    private CauseTreatment TreatmentOf(ProbableCause cause) =>
        cause.CandidateActionId is { } id && catalog.Find(id) is not null ? CauseTreatment.Fix
        : NeedsPersonAtEquipment(cause) ? CauseTreatment.Person
        : CauseTreatment.Support;

    /// <summary>Em qual das sete verificações cada causa aparece.</summary>
    private static string StepKeyOf(string causeCode) => causeCode switch
    {
        CauseCodes.SpoolerNotRunning => PrintingSteps.Spooler.Key,
        CauseCodes.PrinterNoPort => PrintingSteps.Port.Key,
        CauseCodes.DeviceError or CauseCodes.ImpressoraNaoInstalada => PrintingSteps.DeviceError.Key,
        CauseCodes.StuckJobs => PrintingSteps.Queue.Key,
        CauseCodes.DefaultIsVirtual or CauseCodes.NoDefaultPrinter => PrintingSteps.DefaultPrinter.Key,
        _ => PrintingSteps.PrinterState.Key   // pausada, offline, erro ou aviso do equipamento
    };

    private static string ShortLabel(ProbableCause cause) => cause.Code switch
    {
        CauseCodes.PrinterPaused => "pausada",
        CauseCodes.PrinterOffline => "offline",
        CauseCodes.PrinterNoPort => "sem porta configurada",
        CauseCodes.StuckJobs => "trabalhos presos na fila",
        CauseCodes.EquipmentError => "erro no equipamento",
        _ => "com problema"
    };

    private DiagnosticReport Finish(
        DateTimeOffset started, List<ActionRecord> actions, ScenarioAnalysis analysis, PrintingSnapshot snapshot,
        FlowClosing closing, IProgress<GuidedEvent> events)
    {
        events.Report(new FlowClosed(closing));
        var outcome = AnalysisOutcomeBuilder.Build(snapshot, analysis, Headline);
        return new DiagnosticReport
        {
            ReportId = _reportId,
            DiagnosticId = NotPrintingScenario.DiagnosticId,
            ExecutionStatus = ExecutionStatus.Completed,
            OverallStatus = outcome.OverallStatus,
            StartedAtUtc = started,
            CompletedAtUtc = _clock.GetUtcNow(),
            Summary = $"{outcome.Summary} Conclusão: {closing.Message}",
            Findings = outcome.Findings,
            Evidence = outcome.Evidence,
            Sources = outcome.Sources,
            Limitations = outcome.Limitations,
            Recommendations = outcome.Recommendations,
            Actions = CopyOf(actions),
            Closing = closing,
            Timeline = _timeline.Snapshot()
        };
    }

    /// <summary>
    /// A pessoa cancelou na escolha da impressora, antes de qualquer verificação: é um atendimento concluído como cancelado
    /// (a tela diz "Cancelado: nada foi alterado"), mas sem achados, porque nada foi verificado.
    /// </summary>
    private DiagnosticReport CancelledBeforeChecks(DateTimeOffset started, List<ActionRecord> actions, IProgress<GuidedEvent> events)
    {
        var closing = new FlowClosing(FlowResult.Cancelled, ClosingBasis.None, "Você cancelou antes das verificações. Nada foi alterado.");
        events.Report(new FlowClosed(closing));
        return new DiagnosticReport
        {
            ReportId = _reportId,
            DiagnosticId = NotPrintingScenario.DiagnosticId,
            ExecutionStatus = ExecutionStatus.Completed,
            OverallStatus = OverallStatus.NotEvaluated,
            StartedAtUtc = started,
            CompletedAtUtc = _clock.GetUtcNow(),
            Summary = $"{Headline} Conclusão: {closing.Message}",
            Actions = CopyOf(actions),
            Closing = closing,
            Limitations = ["Nenhuma verificação foi feita: o atendimento foi cancelado na escolha da impressora."],
            Timeline = _timeline.Snapshot()
        };
    }

    private DiagnosticReport Failure(
        DateTimeOffset started, List<ActionRecord> actions, ExecutionStatus status, string summary, string error) =>
        new()
        {
            ReportId = _reportId,
            DiagnosticId = NotPrintingScenario.DiagnosticId,
            ExecutionStatus = status,
            OverallStatus = OverallStatus.NotEvaluated,
            StartedAtUtc = started,
            CompletedAtUtc = _clock.GetUtcNow(),
            Summary = summary,
            ErrorMessage = error,
            Actions = CopyOf(actions),
            Limitations = ["Nenhuma conclusão foi tirada: a execução não terminou normalmente."],
            Timeline = _timeline.Snapshot()
        };

    /// <summary>
    /// O relatório de um atendimento que parou no meio (o usuário ficou sem responder, ou o computador desligou):
    /// tudo o que já aconteceu, com o resultado <see cref="FlowResult.Abandoned"/>. Serve para o abandono e para o
    /// rascunho salvo durante o atendimento. Pode ser chamado enquanto o fluxo roda.
    /// </summary>
    /// <param name="reason">Por que parou, em palavras simples (vai no fechamento e na linha do tempo).</param>
    public DiagnosticReport AbandonedReport(string reason)
    {
        DateTimeOffset? startedAt;
        (PrintingSnapshot Snapshot, ScenarioAnalysis Analysis)? analyzed;
        lock (_actions) (startedAt, analyzed) = (_started, _last);

        var started = startedAt ?? _clock.GetUtcNow();
        var closing = new FlowClosing(FlowResult.Abandoned, ClosingBasis.None, reason);
        var timeline = _timeline.Snapshot().Append(new TimelineEntry(_clock.GetUtcNow(), TimelineKind.Interrupted, reason)).ToList();
        var partial = Failure(started, _actions, ExecutionStatus.Cancelled, $"O atendimento parou antes do fim. {reason}", "Atendimento interrompido.")
            with { Closing = closing, Timeline = timeline };

        // O que já tinha sido verificado continua valendo como evidência para o suporte.
        if (analyzed is not { } last) return partial;
        var outcome = AnalysisOutcomeBuilder.Build(last.Snapshot, last.Analysis, Headline);
        return partial with
        {
            OverallStatus = outcome.OverallStatus,
            Summary = $"{outcome.Summary} O atendimento parou antes do fim. {reason}",
            Findings = outcome.Findings,
            Evidence = outcome.Evidence,
            Sources = outcome.Sources,
            Recommendations = outcome.Recommendations,
            Limitations = [.. outcome.Limitations, "O atendimento não chegou ao fim: as conclusões valem só para o que foi verificado até ali."]
        };
    }

    private static List<ActionRecord> CopyOf(List<ActionRecord> actions)
    {
        lock (actions) return [.. actions];
    }

    private static string Describe(Exception ex) => $"{ex.GetType().Name}: {ex.Message}";

    private static void Say(IProgress<GuidedEvent> events, string message) => events.Report(new Narration(message));

    /// <summary>Transforma a narração técnica das verificações em eventos, na mesma ordem (a tela do usuário não os mostra).</summary>
    private sealed class NarrationProgress(IProgress<GuidedEvent> events) : IProgress<DiagnosticProgress>
    {
        public void Report(DiagnosticProgress value) => events.Report(new TechnicalNote(value.Message));
    }

    private static readonly ConfirmationPrompt RetryElevation = new(
        "retry-elevation", "Tentar de novo", "Quer tentar de novo? Um administrador precisa aprovar o aviso do Windows.", ActionLevel.N1);

    /// <summary>Confirmação já dada: usada na nova tentativa, para o usuário não responder duas vezes à mesma pergunta.</summary>
    private sealed class AlreadyConfirmed : IConfirmation
    {
        public static readonly AlreadyConfirmed Instance = new();
        public Task<bool> ConfirmAsync(ConfirmationPrompt prompt, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    /// <summary>Repassa a confirmação ao usuário e, se ele disser "sim", avisa a tela antes de a ação executar.</summary>
    private sealed class AnnounceOnConfirm(IConfirmation inner, Action onYes) : IConfirmation
    {
        public async Task<bool> ConfirmAsync(ConfirmationPrompt prompt, CancellationToken cancellationToken)
        {
            var yes = await inner.ConfirmAsync(prompt, cancellationToken);
            if (yes) onYes();
            return yes;
        }
    }
}
