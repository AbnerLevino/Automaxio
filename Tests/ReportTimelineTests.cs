using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Engine;
using AutomationPlatform.Host.Desktop.Chat;
using AutomationPlatform.Host.Desktop.Guided;

namespace AutomationPlatform.Tests;

/// <summary>Relatório 1.4: identidade, linha do tempo, abandono por falta de resposta e a reconferência da condição.</summary>
public class ReportTimelineTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private sealed class Catalog(params IRemediationAction[] actions) : IActionCatalog
    {
        public IRemediationAction? Find(string actionId) => actions.FirstOrDefault(a => a.Id == actionId);
    }

    private static GuidedNotPrintingFlow Flow(GuidedWorld world, IUserInteraction user, params IRemediationAction[] actions) =>
        new(world.Scenario(), new Catalog(actions), new RemediationPipeline(new InMemoryAuditLog()), user);

    private static void PauseX(GuidedWorld w) => w.Printers(GuidedWorld.Usb("Impressora X", isDefault: true, extended: 8));
    private static void FixX(GuidedWorld w) => w.Printers(GuidedWorld.Usb("Impressora X", isDefault: true));

    // ---------- linha do tempo ----------

    [Fact]
    public async Task Relatorio_tem_identidade_e_a_linha_do_tempo_traz_etapas_causa_acao_e_fechamento_na_ordem()
    {
        var world = new GuidedWorld();
        PauseX(world);
        var user = new FakeUserInteraction().WillConfirm(true).WillAnswerResolved(ResolutionAnswer.Worked);
        var flow = Flow(world, user, new FixAction(PrinterActionIds.ResumePrinter, () => FixX(world)));

        var report = await flow.RunAsync(new EventLog());

        Assert.Equal(flow.ReportId, report.ReportId);
        Assert.NotEqual(Guid.Empty, report.ReportId);
        var kinds = report.Timeline.Select(e => e.Kind).ToList();
        Assert.Equal(TimelineKind.Narration, kinds[0]);
        Assert.True(kinds.IndexOf(TimelineKind.StepFinished) < kinds.IndexOf(TimelineKind.CauseFound));
        Assert.True(kinds.IndexOf(TimelineKind.Question) < kinds.IndexOf(TimelineKind.CauseFound));   // 1ª pergunta: quais impressoras analisar
        var confirm = report.Timeline.ToList().FindIndex(e => e.Kind == TimelineKind.Question && e.Data!["type"] == "confirm");
        Assert.True(kinds.IndexOf(TimelineKind.CauseFound) < confirm);
        Assert.True(confirm < kinds.IndexOf(TimelineKind.Action));   // a confirmação da correção vem antes da ação
        Assert.Equal(TimelineKind.Closing, kinds[^1]);
        // Duas rodadas das sete verificações (a primeira e a conferência depois da correção), cada uma com início e fim.
        Assert.Equal(2 * 7 * 2, report.Timeline.Count(e => e.Kind is TimelineKind.StepStarted or TimelineKind.StepFinished));
        Assert.Contains(report.Timeline, e => e.Kind == TimelineKind.TechnicalNote);
        Assert.True(report.Timeline.Zip(report.Timeline.Skip(1)).All(p => p.First.AtUtc <= p.Second.AtUtc));
    }

    [Fact]
    public async Task Cada_pergunta_vem_seguida_da_resposta_do_usuario_inclusive_a_impressora_escolhida()
    {
        var world = new GuidedWorld();
        world.Printers(GuidedWorld.Pdf(isDefault: true), GuidedWorld.Usb("Impressora A", extended: 8), GuidedWorld.Usb("Impressora B"));
        var user = new FakeUserInteraction().WillChoose("Impressora A");

        var report = await Flow(world, user).RunAsync(new EventLog());

        var question = report.Timeline.First(e => e.Kind == TimelineKind.Question);
        Assert.Equal("choose", question.Data!["type"]);
        Assert.Equal("true", question.Data["multiple"]);   // a pessoa marca uma ou mais
        Assert.All(new[] { "Microsoft Print to PDF (virtual)", "Impressora A", "Impressora B" }, label => Assert.Contains(label, question.Data["options"]));
        var answer = report.Timeline[report.Timeline.ToList().IndexOf(question) + 1];
        Assert.Equal(TimelineKind.Answer, answer.Kind);
        Assert.Equal("Impressora A — porta USB001", answer.Text);   // o rótulo da opção: nome e porta
        Assert.Equal("Impressora A", answer.Data!["answer"]);   // o id da opção, sem o rótulo
    }

    [Fact]
    public async Task Respostas_de_confirmacao_acao_fisica_e_fechamento_ficam_registradas_em_palavras()
    {
        var world = new GuidedWorld();
        world.Printers(GuidedWorld.Usb("Impressora X", isDefault: true, error: 8));
        var user = new FakeUserInteraction().WillDoPhysical(PhysicalActionReply.Done).WillAnswerResolved(ResolutionAnswer.StillNotWorking);
        user.OnPhysicalAction = () => FixX(world);

        var report = await Flow(world, user).RunAsync(new EventLog());

        var answers = report.Timeline.Where(e => e.Kind == TimelineKind.Answer).Select(e => e.Text).ToList();
        Assert.Equal(["Impressora X — porta USB001", "Fiz", "Continua sem funcionar"], answers);   // a 1ª resposta é a escolha das impressoras
    }

    [Fact]
    public async Task Linha_do_tempo_e_identidade_vao_e_voltam_pelo_json()
    {
        var world = new GuidedWorld();
        PauseX(world);
        var report = await Flow(world, new FakeUserInteraction()).RunAsync(new EventLog());
        report = report with { Origin = new ReportOrigin("LOJA-01", "CAIXA-02", "1.0.0", IsDemo: true) };

        var back = ReportSerializer.Deserialize(ReportSerializer.Serialize(report));

        Assert.Equal(report.ReportId, back.ReportId);
        Assert.Equal(report.Origin, back.Origin);
        Assert.Equal(report.Timeline.Count, back.Timeline.Count);
        Assert.Equal(report.Timeline[^1].Kind, back.Timeline[^1].Kind);
        Assert.Equal(report.Timeline.First(e => e.Data is { Count: > 0 }).Data, back.Timeline.First(e => e.Data is { Count: > 0 }).Data);
    }

    [Fact]
    public void Relatorio_anterior_a_1_4_continua_lendo_com_campos_novos_vazios()
    {
        const string old = """
            { "schemaVersion": "1.3", "diagnosticId": "printing.not-printing", "executionStatus": "Completed",
              "overallStatus": "Inconclusive", "startedAtUtc": "2026-11-01T10:00:00+00:00",
              "completedAtUtc": "2026-11-01T10:01:00+00:00", "summary": "ok" }
            """;

        var report = ReportSerializer.Deserialize(old);

        Assert.Equal("1.3", report.SchemaVersion);
        Assert.Null(report.ReportId);
        Assert.Null(report.Origin);
        Assert.Empty(report.Timeline);
    }

    // ---------- relatório parcial (abandono e rascunho) ----------

    [Fact]
    public async Task Relatorio_abandonado_tem_o_que_aconteceu_ate_ali_e_as_evidencias_ja_coletadas()
    {
        var world = new GuidedWorld();
        world.Printers(GuidedWorld.Usb("Impressora X", isDefault: true, error: 8));
        var asked = new TaskCompletionSource();
        var user = new BlockingPhysical(asked);
        var flow = Flow(world, user);
        using var cts = new CancellationTokenSource();

        var running = flow.RunAsync(new EventLog(), cts.Token);
        await asked.Task.WaitAsync(Limit);
        var partial = flow.AbandonedReport("O atendimento ficou sem resposta.");
        await cts.CancelAsync();
        await running.WaitAsync(Limit);

        Assert.Equal(flow.ReportId, partial.ReportId);
        Assert.Equal(FlowResult.Abandoned, partial.Closing!.Result);
        Assert.Equal(ExecutionStatus.Cancelled, partial.ExecutionStatus);
        Assert.Equal(TimelineKind.Question, partial.Timeline[^2].Kind);
        Assert.Equal(TimelineKind.Interrupted, partial.Timeline[^1].Kind);
        Assert.NotEmpty(partial.Findings);
        Assert.Contains("parou antes do fim", partial.Summary);
    }

    [Fact]
    public void Relatorio_abandonado_antes_de_qualquer_verificacao_ainda_e_valido()
    {
        var flow = Flow(new GuidedWorld(), new FakeUserInteraction());

        var partial = flow.AbandonedReport("Parou.");

        Assert.Equal(FlowResult.Abandoned, partial.Closing!.Result);
        Assert.Equal(OverallStatus.NotEvaluated, partial.OverallStatus);
        Assert.Single(partial.Timeline);
    }

    /// <summary>Responde tudo, menos o pedido de ação física, que fica esperando até o cancelamento.</summary>
    private sealed class BlockingPhysical(TaskCompletionSource asked) : IUserInteraction
    {
        public Task<bool> ConfirmAsync(ConfirmationPrompt prompt, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<Choice?> ChooseAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken) => Task.FromResult<Choice?>(null);
        public Task<IReadOnlyList<Choice>?> ChooseManyAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Choice>?>(options);   // marca todas: o teste quer chegar ao pedido físico
        public Task<ResolutionAnswer> AskIfResolvedAsync(string question, CancellationToken cancellationToken) => Task.FromResult(ResolutionAnswer.CannotTest);

        public async Task<PhysicalActionReply> RequestPhysicalActionAsync(string instruction, CancellationToken cancellationToken)
        {
            asked.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return PhysicalActionReply.Cancel;
        }
    }

    // ---------- inatividade na janela ----------

    private sealed class Kit
    {
        public GuidedWorld World { get; } = new();
        public FakeGuidedScreen Screen { get; } = new();
        public InMemoryReportSink Sink { get; } = new();
        public List<DiagnosticReport> Drafts { get; } = [];

        public Task<DiagnosticReport> RunAsync(TimeSpan inactivity) =>
            new GuidedPresenter(ChatPacing.Instant, Sink, inactivity) { Drafts = Drafts.Add }
                .RunAsync(user => Flow(World, user), Screen, CancellationToken.None)
                .WaitAsync(Limit);
    }

    [Fact]
    public async Task Pergunta_sem_resposta_ate_o_limite_encerra_como_abandonado_e_entrega_o_relatorio_parcial()
    {
        var kit = new Kit();
        kit.World.Printers(GuidedWorld.Usb("Impressora X", isDefault: true, error: 8));
        kit.Screen.IgnorePhysical = true;

        var report = await kit.RunAsync(TimeSpan.FromMilliseconds(150));

        Assert.Equal(FlowResult.Abandoned, report.Closing!.Result);
        Assert.Same(report, Assert.Single(kit.Sink.Reports));
        Assert.Equal(1, kit.Screen.Withdrawn);
        Assert.Equal("conclusion:Atendimento encerrado por falta de resposta", kit.Screen.Log.Last(l => l.StartsWith("conclusion:")));
        Assert.Equal("closed", kit.Screen.Log[^1]);
        Assert.False(kit.Screen.FeedbackAsked);
        Assert.Contains("segundos sem resposta", report.Closing.Message);
    }

    [Fact]
    public async Task Sumir_na_tela_de_avaliacao_nao_vira_abandono_o_relatorio_sai_sem_avaliacao()
    {
        var kit = new Kit();
        PauseX(kit.World);
        kit.Screen.IgnoreFeedback = true;

        var report = await kit.RunAsync(TimeSpan.FromMilliseconds(150));

        Assert.Equal(FlowResult.NotResolved, report.Closing!.Result);
        Assert.Null(Assert.Single(kit.Sink.Reports).Feedback);
        Assert.Equal("closed", kit.Screen.Log[^1]);
    }

    [Fact]
    public async Task Avaliacao_entra_na_linha_do_tempo()
    {
        var kit = new Kit();
        PauseX(kit.World);
        kit.Screen.Feedback = ServiceFeedback.Create(4, "Rápido");

        var report = await kit.RunAsync(GuidedPresenter.DefaultInactivityLimit);

        var entry = report.Timeline[^1];
        Assert.Equal(TimelineKind.Feedback, entry.Kind);
        Assert.Equal("4", entry.Data!["rating"]);
        Assert.Contains("Rápido", entry.Text);
    }

    [Fact]
    public async Task A_cada_passo_mostrado_sai_um_rascunho_do_mesmo_atendimento()
    {
        var kit = new Kit();
        kit.World.Printers(GuidedWorld.Pdf(isDefault: true), GuidedWorld.Usb("Impressora A", extended: 8), GuidedWorld.Usb("Impressora B"));
        kit.Screen.WillChoose("Impressora A");

        var report = await kit.RunAsync(GuidedPresenter.DefaultInactivityLimit);

        Assert.True(kit.Drafts.Count > 5);
        Assert.All(kit.Drafts, d => Assert.Equal(report.ReportId, d.ReportId));
        Assert.All(kit.Drafts, d => Assert.Equal(FlowResult.Abandoned, d.Closing!.Result));
        // Enquanto a pergunta esperava, o rascunho já existia, sem a resposta; o último já tem a escolha.
        Assert.Contains(kit.Drafts, d => d.Timeline.Any(e => e.Kind == TimelineKind.Question) && !d.Timeline.Any(e => e.Kind == TimelineKind.Answer));
        Assert.Contains(kit.Drafts[^1].Timeline, e => e is { Kind: TimelineKind.Answer, Text: "Impressora A — porta USB001" });
    }

    // ---------- reconferir a condição quando a confirmação demora ----------

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class SlowConfirmation(ManualClock clock, TimeSpan delay, Action? meanwhile = null) : IConfirmation
    {
        public Task<bool> ConfirmAsync(ConfirmationPrompt prompt, CancellationToken cancellationToken)
        {
            clock.Now += delay;
            meanwhile?.Invoke();
            return Task.FromResult(true);
        }
    }

    private sealed class CountingAction : IRemediationAction
    {
        public int PreconditionChecks { get; private set; }
        public bool Executed { get; private set; }
        public bool StillNeeded { get; set; } = true;

        public string Id => "test.action";
        public string DisplayName => "Ação de teste";
        public ActionLevel Level => ActionLevel.N1;
        public string DescribeForConfirmation(ActionTarget target) => "Vou fazer o teste.";

        public Task<PreconditionResult> CheckPreconditionAsync(ActionTarget target, CancellationToken cancellationToken)
        {
            PreconditionChecks++;
            return Task.FromResult(StillNeeded ? PreconditionResult.Ok : PreconditionResult.Not("a impressora já foi retomada"));
        }

        public Task<ExecutionResult> ExecuteAsync(ActionTarget target, CancellationToken cancellationToken)
        {
            Executed = true;
            return Task.FromResult(new ExecutionResult(ExecutionOutcome.Done));
        }

        public Task<VerificationResult> VerifyAsync(ActionTarget target, CancellationToken cancellationToken) =>
            Task.FromResult(new VerificationResult(VerificationOutcome.Resolved, "ok"));
    }

    [Fact]
    public async Task Confirmacao_rapida_nao_reconfere_a_condicao()
    {
        var clock = new ManualClock();
        var action = new CountingAction();

        var record = await new RemediationPipeline(new InMemoryAuditLog(), clock)
            .RunAsync(action, new ActionTarget("X"), new SlowConfirmation(clock, TimeSpan.FromSeconds(20)));

        Assert.Equal(1, action.PreconditionChecks);
        Assert.Equal(ActionStatus.Resolved, record.Status);
    }

    [Fact]
    public async Task Confirmacao_demorada_reconfere_e_se_a_situacao_mudou_nada_e_executado()
    {
        var clock = new ManualClock();
        var action = new CountingAction();

        var record = await new RemediationPipeline(new InMemoryAuditLog(), clock)
            .RunAsync(action, new ActionTarget("X"), new SlowConfirmation(clock, TimeSpan.FromMinutes(12), () => action.StillNeeded = false));

        Assert.Equal(2, action.PreconditionChecks);
        Assert.False(action.Executed);
        Assert.Equal(ActionStatus.PreconditionFailed, record.Status);
        Assert.True(record.Confirmed);
        Assert.Contains("enquanto a confirmação esperava", record.Summary);
    }

    [Fact]
    public async Task Confirmacao_demorada_com_a_situacao_igual_executa_normalmente()
    {
        var clock = new ManualClock();
        var action = new CountingAction();

        var record = await new RemediationPipeline(new InMemoryAuditLog(), clock)
            .RunAsync(action, new ActionTarget("X"), new SlowConfirmation(clock, RemediationPipeline.RecheckAfter));

        Assert.Equal(2, action.PreconditionChecks);
        Assert.True(action.Executed);
        Assert.Equal(ActionStatus.Resolved, record.Status);
    }
}
