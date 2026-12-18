using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Analysis;
using AutomationPlatform.Server.Api.Catalog;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Tests;

/// <summary>Visão geral, resolução e frases de atenção: cálculo puro, sobre atendimentos montados à mão.</summary>
public class AnalysisTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 14, 0, 0, TimeSpan.Zero);

    private static AttendanceFacts Facts(string? cause = "printer.paused", string? title = "Impressora pausada",
        PrinterCategory? category = PrinterCategory.Thermal, string? model = "i9", DriverStatus driver = DriverStatus.Matches, int repeat = 0) =>
        new(cause, title, category, "Elgin", model, driver, repeat);

    private static JourneyInput In(int number, AutomationResult result, AttendanceFacts? facts = null,
        ServiceFeedback? feedback = null, ClosingBasis? basis = null, IReadOnlyList<ActionRecord>? actions = null,
        IReadOnlyList<TimelineEntry>? timeline = null)
    {
        var report = Reports.Make(timeline: timeline ?? [], started: T0.AddMinutes(number)) with
        {
            Feedback = feedback,
            Closing = basis is { } b ? new FlowClosing(FlowResult.Resolved, b, "Fim.") : null,
            Actions = actions ?? []
        };
        return new JourneyInput(number, result, report, facts ?? Facts());
    }

    private static ActionRecord Action(string id, ActionStatus status, bool confirmed = true) => new()
    {
        ActionId = id, DisplayName = id, Level = ActionLevel.N1, StartedAtUtc = T0, CompletedAtUtc = T0, Status = status,
        Confirmed = confirmed, Summary = "s"
    };

    // ---------- visão geral ----------

    [Fact]
    public void Conta_todos_os_destinos_inclusive_os_zerados()
    {
        var overview = OverviewAnalyzer.Analyze([
            In(1, AutomationResult.Resolved), In(2, AutomationResult.Resolved), In(3, AutomationResult.NotResolved),
            In(4, AutomationResult.Inconclusive), In(5, AutomationResult.Abandoned)], []);

        Assert.Equal(5, overview.Total);
        Assert.Equal(2, overview.Destinations.Single(d => d.Destination == Destination.ResolvedByAutomation).Count);
        Assert.Equal(2, overview.Destinations.Single(d => d.Destination == Destination.ForwardedToSupport).Count);
        Assert.Equal(1, overview.Destinations.Single(d => d.Destination == Destination.Abandoned).Count);
        Assert.Equal(0, overview.Destinations.Single(d => d.Destination == Destination.Failed).Count);
    }

    [Fact]
    public void Reacao_conta_quem_avaliou_a_distribuicao_das_notas_e_os_comentarios_recentes()
    {
        var overview = OverviewAnalyzer.Analyze([
            In(1, AutomationResult.Resolved, feedback: new ServiceFeedback(5, "Rápido!")),
            In(2, AutomationResult.Resolved, feedback: new ServiceFeedback(5, null)),
            In(3, AutomationResult.NotResolved, feedback: new ServiceFeedback(2, "Não resolveu.")),
            In(4, AutomationResult.Resolved)], []);

        Assert.Equal(3, overview.Reaction.Rated);
        Assert.Equal(2, overview.Reaction.Ratings.Single(r => r.Rating == 5).Count);
        Assert.Equal(0, overview.Reaction.Ratings.Single(r => r.Rating == 4).Count);
        Assert.Equal(2, overview.Reaction.Commented);
        Assert.Equal([3, 1], overview.Reaction.Comments.Select(c => c.Number));   // do mais novo para o mais antigo
    }

    [Fact]
    public void Base_da_conclusao_separa_leitura_do_computador_de_palavra_do_usuario()
    {
        var overview = OverviewAnalyzer.Analyze([
            In(1, AutomationResult.Resolved, basis: ClosingBasis.ObjectiveVerification),
            In(2, AutomationResult.Resolved, basis: ClosingBasis.UserAnswer),
            In(3, AutomationResult.Resolved, basis: ClosingBasis.UserAnswer),
            In(4, AutomationResult.Resolved),
            In(5, AutomationResult.NotResolved, basis: ClosingBasis.UserAnswer)], []);

        Assert.Equal(new ConclusionBasis(ByUserAnswer: 2, ByObjectiveReading: 1, NotApplicable: 1), overview.Basis);
    }

    // ---------- resolução ----------

    [Fact]
    public void Causas_mostram_resolvidos_e_encaminhados_e_os_sem_causa_ficam_a_parte()
    {
        var resolution = ResolutionAnalyzer.Analyze([
            In(1, AutomationResult.NotResolved), In(2, AutomationResult.NotResolved), In(3, AutomationResult.Resolved),
            In(4, AutomationResult.Resolved, Facts("spooler.stopped", "Serviço parado")),
            In(5, AutomationResult.Inconclusive, Facts(cause: null, title: null))]);

        Assert.Equal(5, resolution.Total);
        Assert.Equal(1, resolution.WithoutCause);
        var paused = resolution.Causes.First();
        Assert.Equal("printer.paused", paused.Code);   // a que mais foi encaminhada vem primeiro
        Assert.Equal((3, 1, 2), (paused.Attendances, paused.Resolved, paused.Forwarded));
        Assert.Equal((1, 1, 0), (resolution.Causes[1].Attendances, resolution.Causes[1].Resolved, resolution.Causes[1].Forwarded));
    }

    [Fact]
    public void Acoes_contam_cada_desfecho_das_tentativas()
    {
        var resolution = ResolutionAnalyzer.Analyze([
            In(1, AutomationResult.Resolved, actions: [Action("restart", ActionStatus.Resolved)]),
            In(2, AutomationResult.NotResolved, actions: [Action("restart", ActionStatus.ElevationDenied)]),
            In(3, AutomationResult.NotResolved, actions: [Action("restart", ActionStatus.NotConfirmed, confirmed: false)])]);

        var restart = Assert.Single(resolution.Actions);
        Assert.Equal(3, restart.Tried);
        Assert.Equal(2, restart.Confirmed);
        Assert.Equal((1, 1, 1), (restart.Resolved, restart.ElevationDenied, restart.NotConfirmed));
    }

    [Fact]
    public void Equipamento_agrupa_por_categoria_modelo_driver_e_conta_reincidencia()
    {
        var resolution = ResolutionAnalyzer.Analyze([
            In(1, AutomationResult.Resolved, Facts(repeat: 0)),
            In(2, AutomationResult.NotResolved, Facts(driver: DriverStatus.Older, repeat: 1)),
            In(3, AutomationResult.NotResolved, Facts(category: null, model: null, driver: DriverStatus.NotCatalogued))]);

        Assert.Equal(1, resolution.Equipment.Repeating);
        Assert.Equal(2, resolution.Equipment.Categories.Single(c => c.Category == PrinterCategory.Thermal).Attendances);
        Assert.Equal(1, resolution.Equipment.Categories.Single(c => c.Category is null).Attendances);   // sem inventar categoria
        var model = Assert.Single(resolution.Equipment.Models);
        Assert.Equal((2, 1), (model.Attendances, model.Resolved));
        Assert.Equal(1, resolution.Equipment.Drivers.Single(d => d.Status == DriverStatus.Older).Attendances);
    }

    // ---------- frases de atenção ----------

    private static IReadOnlyList<Attention> AttentionFor(params JourneyInput[] inputs)
    {
        var list = (IReadOnlyList<JourneyInput>)inputs;
        return AttentionRules.Build(list, JourneyAnalyzer.Analyze(list), ResolutionAnalyzer.Analyze(list));
    }

    [Fact]
    public void Causa_com_tres_atendimentos_e_nenhum_resolvido_vira_frase_com_link()
    {
        var attention = AttentionFor(In(1, AutomationResult.NotResolved), In(2, AutomationResult.NotResolved), In(3, AutomationResult.Inconclusive));

        var sentence = Assert.Single(attention, a => a.Code == "cause-never-resolved");
        Assert.Contains("Impressora pausada", sentence.Text);
        Assert.Equal("causa=printer.paused", sentence.Query);
    }

    [Fact]
    public void Causa_com_um_resolvido_ou_com_poucos_atendimentos_nao_gera_frase()
    {
        Assert.Empty(AttentionFor(In(1, AutomationResult.NotResolved), In(2, AutomationResult.NotResolved)));
        Assert.Empty(AttentionFor(In(1, AutomationResult.NotResolved), In(2, AutomationResult.NotResolved), In(3, AutomationResult.Resolved)));
    }

    [Fact]
    public void Passo_onde_tres_ou_mais_pararam_vira_frase()
    {
        JourneyInput Stuck(int n) => In(n, AutomationResult.Abandoned, Facts(cause: null, title: null),
            timeline: [new(T0, TimelineKind.StepStarted, "Fila", new Dictionary<string, string> { ["step"] = "queue" })]);

        var sentence = Assert.Single(AttentionFor(Stuck(1), Stuck(2), Stuck(3)), a => a.Code == "stopped-at-step");

        Assert.Contains("3 atendimentos pararam em “Fila”", sentence.Text);
        Assert.Equal("parouEm=queue", sentence.Query);
    }

    [Fact]
    public void Pergunta_muito_mais_lenta_que_as_do_mesmo_tipo_vira_frase_so_com_amostra_suficiente()
    {
        JourneyInput Asked(int n, string question, double wait) => In(n, AutomationResult.Resolved, Facts(cause: null, title: null), timeline: [
            new(T0, TimelineKind.Question, question, new Dictionary<string, string> { ["type"] = "choose" }),
            new(T0.AddSeconds(wait), TimelineKind.Answer, "ok", new Dictionary<string, string> { ["type"] = "choose", ["answer"] = "ok" })]);

        var inputs = Enumerable.Range(1, 5).Select(n => Asked(n, "Pergunta rápida", 4))
            .Concat(Enumerable.Range(6, 5).Select(n => Asked(n, "Pergunta lenta", 60))).ToArray();

        var sentence = Assert.Single(AttentionFor(inputs), a => a.Code == "slow-question");

        Assert.Contains("Pergunta lenta", sentence.Text);
        Assert.Contains("1min 0s", sentence.Text);
    }

    [Fact]
    public void Nunca_passa_de_cinco_frases()
    {
        var inputs = new List<JourneyInput>();
        for (var c = 0; c < 8; c++)
            for (var i = 0; i < 3; i++)
                inputs.Add(In(c * 10 + i, AutomationResult.NotResolved, Facts(cause: $"c{c}", title: $"Causa {c}")));

        Assert.Equal(AttentionRules.MaxSentences, AttentionFor([.. inputs]).Count);
    }

    [Fact]
    public void Causa_conhecida_ganha_um_nome_que_nao_depende_da_impressora()
    {
        var resolution = ResolutionAnalyzer.Analyze([
            In(1, AutomationResult.NotResolved, Facts("PRINTER_PAUSED", "A fila 'Elgin I9' está pausada")),
            In(2, AutomationResult.NotResolved, Facts("PRINTER_PAUSED", "A fila 'Epson TM' está pausada"))]);

        var cause = Assert.Single(resolution.Causes);
        Assert.Equal("Impressora pausada", cause.Title);
        Assert.Equal(2, cause.Attendances);
    }

    [Fact]
    public void Causa_de_codigo_desconhecido_mantem_o_titulo_que_o_relatorio_trouxe()
    {
        var resolution = ResolutionAnalyzer.Analyze([In(1, AutomationResult.NotResolved, Facts("CODIGO_NOVO", "Algo novo aconteceu"))]);

        Assert.Equal("Algo novo aconteceu", Assert.Single(resolution.Causes).Title);
    }

    [Fact]
    public void Causa_conta_quantos_atendimentos_nunca_tiveram_correcao_tentada()
    {
        var resolution = ResolutionAnalyzer.Analyze([
            In(1, AutomationResult.Resolved, actions: [Action("printing.printer.resume", ActionStatus.Resolved)]),
            In(2, AutomationResult.NotResolved),
            In(3, AutomationResult.NotResolved, actions: [Action("printing.testpage.print", ActionStatus.Resolved)]),   // só conferência
            In(4, AutomationResult.NotResolved, actions: [Action("printing.printer.resume", ActionStatus.NotConfirmed, confirmed: false)])]);

        var cause = Assert.Single(resolution.Causes);
        Assert.Equal(4, cause.Attendances);
        Assert.Equal(2, cause.WithoutCorrection);   // a recusa do usuário (4) já é uma correção tentada: o fluxo sabia corrigir
    }
}
