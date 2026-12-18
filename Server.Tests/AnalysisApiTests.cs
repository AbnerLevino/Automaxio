using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Analysis;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Tests;

/// <summary>A análise pela API inteira: relatórios enviados como a máquina envia, leituras como o painel faz.</summary>
public class AnalysisApiTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 14, 0, 0, TimeSpan.Zero);

    private static TimelineEntry At(double s, TimelineKind kind, string text, params (string Key, string Value)[] data) =>
        new(T0.AddSeconds(s), kind, text, data.ToDictionary(p => p.Key, p => p.Value));

    private static DiagnosticReport WithSteps(FlowResult result, bool stopInQueue, string machine = "CAIXA-01") =>
        Reports.Make(result, machine: machine, timeline: stopInQueue
            ?
            [
                At(0, TimelineKind.StepStarted, "Serviço de impressão", ("step", "spooler")),
                At(1, TimelineKind.StepFinished, "Serviço: ok", ("step", "spooler"), ("verdict", "Healthy")),
                At(2, TimelineKind.StepStarted, "Fila", ("step", "queue")),
                At(900, TimelineKind.Interrupted, "Sem resposta.")
            ]
            :
            [
                At(0, TimelineKind.StepStarted, "Serviço de impressão", ("step", "spooler")),
                At(1, TimelineKind.StepFinished, "Serviço: ok", ("step", "spooler"), ("verdict", "Healthy")),
                At(2, TimelineKind.CauseFound, "Impressora pausada", ("code", "printer.paused"), ("title", "Impressora pausada")),
                At(30, TimelineKind.Closing, "Fim", ("result", result.ToString()), ("basis", "None"))
            ]);

    [Fact]
    public async Task Visao_geral_conta_os_destinos_dos_atendimentos_enviados()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(WithSteps(FlowResult.Resolved, stopInQueue: false, machine: "A"));
        await painel.SendOkAsync(WithSteps(FlowResult.NotResolved, stopInQueue: false, machine: "B"));
        await painel.SendOkAsync(WithSteps(FlowResult.Abandoned, stopInQueue: true, machine: "C"));

        var overview = await painel.GetAsync<Overview>("/api/analise/visao-geral");

        Assert.Equal(3, overview.Total);
        Assert.Equal(1, overview.Destinations.Single(d => d.Destination == Destination.ResolvedByAutomation).Count);
        Assert.Equal(1, overview.Destinations.Single(d => d.Destination == Destination.ForwardedToSupport).Count);
        Assert.Equal(1, overview.Destinations.Single(d => d.Destination == Destination.Abandoned).Count);
    }

    [Fact]
    public async Task Jornada_mostra_onde_o_abandono_parou()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(WithSteps(FlowResult.Resolved, stopInQueue: false, machine: "A"));
        await painel.SendOkAsync(WithSteps(FlowResult.Abandoned, stopInQueue: true, machine: "B"));

        var journey = await painel.GetAsync<JourneyAnalysis>("/api/analise/jornada");

        Assert.Equal(2, journey.Steps.Single(s => s.Key == "spooler").Arrived);
        Assert.Equal(1, journey.Steps.Single(s => s.Key == "queue").StoppedHere);
    }

    [Fact]
    public async Task Resolucao_agrupa_por_causa()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(WithSteps(FlowResult.Resolved, stopInQueue: false, machine: "A"));
        await painel.SendOkAsync(WithSteps(FlowResult.NotResolved, stopInQueue: false, machine: "B"));

        var resolution = await painel.GetAsync<Resolution>("/api/analise/resolucao");

        var cause = Assert.Single(resolution.Causes);
        Assert.Equal((2, 1, 1), (cause.Attendances, cause.Resolved, cause.Forwarded));
    }

    [Fact]
    public async Task Periodo_e_demonstracao_valem_para_a_analise()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, demo: true, machine: "A"));
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, machine: "B"));

        Assert.Equal(1, (await painel.GetAsync<Overview>("/api/analise/visao-geral?demo=true")).Total);
        Assert.Equal(1, (await painel.GetAsync<Overview>("/api/analise/visao-geral?demo=false")).Total);
        Assert.Equal(0, (await painel.GetAsync<Overview>("/api/analise/visao-geral?de=2030-01-01")).Total);
    }

    [Fact]
    public async Task Lista_traz_destino_e_percurso_e_filtra_por_destino()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(WithSteps(FlowResult.Resolved, stopInQueue: false, machine: "A"));
        await painel.SendOkAsync(WithSteps(FlowResult.NotResolved, stopInQueue: false, machine: "B"));
        await painel.SendOkAsync(WithSteps(FlowResult.Inconclusive, stopInQueue: false, machine: "C"));

        var forwarded = await painel.GetAsync<TicketPage>("/api/chamados?destino=ForwardedToSupport");
        var all = await painel.GetAsync<TicketPage>("/api/chamados");

        Assert.Equal(2, forwarded.Total);
        Assert.All(forwarded.Items, i => Assert.Equal(Destination.ForwardedToSupport, i.Destination));
        Assert.Equal(1, all.Items.First().Journey.Steps);   // só o passo "spooler" foi iniciado
    }

    [Fact]
    public async Task Lista_filtra_pelo_passo_onde_parou_e_pela_causa()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(WithSteps(FlowResult.Abandoned, stopInQueue: true, machine: "STUCK"));
        await painel.SendOkAsync(WithSteps(FlowResult.NotResolved, stopInQueue: false, machine: "OTHER"));

        var stopped = await painel.GetAsync<TicketPage>("/api/chamados?parouEm=queue");
        var cause = await painel.GetAsync<TicketPage>("/api/chamados?causa=printer.paused");

        Assert.Equal("STUCK", Assert.Single(stopped.Items).MachineName);
        Assert.Equal(1, stopped.Total);
        Assert.Equal("OTHER", Assert.Single(cause.Items).MachineName);
    }

    [Fact]
    public async Task Lista_filtra_pela_pergunta_respondida_e_pela_resposta()
    {
        using var painel = new PainelFactory();
        TimelineEntry Ask(double s) => At(s, TimelineKind.Question, "Qual impressora?", ("type", "choose"));
        TimelineEntry Reply(double s, string label) => At(s, TimelineKind.Answer, label, ("type", "choose"), ("answer", label));
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, machine: "EPSON", timeline: [Ask(1), Reply(5, "Epson")]));
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, machine: "ELGIN", timeline: [Ask(1), Reply(5, "Elgin")]));

        var epson = await painel.GetAsync<TicketPage>("/api/chamados?pergunta=choose%3AQual%20impressora%3F&resposta=Epson");
        var asked = await painel.GetAsync<TicketPage>("/api/chamados?pergunta=choose%3AQual%20impressora%3F");

        Assert.Equal("EPSON", Assert.Single(epson.Items).MachineName);
        Assert.Equal(2, asked.Total);
    }

    [Fact]
    public async Task Visao_geral_compara_com_o_periodo_anterior_de_mesmo_tamanho()
    {
        using var painel = new PainelFactory();
        // Período escolhido: 10 a 12 (3 dias). O anterior: 7 a 9.
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, machine: "A", started: new DateTimeOffset(2026, 11, 11, 15, 0, 0, TimeSpan.Zero)));
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, machine: "B", started: new DateTimeOffset(2026, 11, 8, 15, 0, 0, TimeSpan.Zero)));
        await painel.SendOkAsync(Reports.Make(FlowResult.NotResolved, machine: "C", started: new DateTimeOffset(2026, 11, 9, 15, 0, 0, TimeSpan.Zero)));
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, machine: "D", started: new DateTimeOffset(2026, 11, 1, 15, 0, 0, TimeSpan.Zero)));   // antes de tudo

        var overview = await painel.GetAsync<Overview>("/api/analise/visao-geral?de=2026-11-10&ate=2026-11-12");

        Assert.Equal(1, overview.Total);
        Assert.Equal(new PreviousPeriod(new DateOnly(2026, 11, 7), new DateOnly(2026, 11, 9), Total: 2, Resolved: 1), overview.Previous);
    }

    [Fact]
    public async Task Visao_geral_sem_as_duas_datas_nao_tem_periodo_anterior()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved));

        var overview = await painel.GetAsync<Overview>("/api/analise/visao-geral");

        Assert.Null(overview.Previous);
    }

    [Theory]
    [InlineData("2026-11-10", "2026-11-23", "2026-10-27", "2026-11-09")]   // 14 dias → 14 dias
    [InlineData("2026-11-10", "2026-11-10", "2026-11-09", "2026-11-09")]   // um dia só
    [InlineData("2026-03-01", "2026-03-03", "2026-02-26", "2026-02-28")]   // vira o mês
    public void Periodo_anterior_tem_o_mesmo_numero_de_dias_e_termina_na_vespera(string from, string to, string expectedFrom, string expectedTo)
    {
        var previous = PeriodMath.Previous(DateOnly.Parse(from), DateOnly.Parse(to));

        Assert.Equal((DateOnly.Parse(expectedFrom), DateOnly.Parse(expectedTo)), previous);
    }

    [Fact]
    public void Periodo_anterior_nao_existe_sem_as_duas_datas_ou_com_datas_trocadas()
    {
        Assert.Null(PeriodMath.Previous(null, new DateOnly(2026, 11, 10)));
        Assert.Null(PeriodMath.Previous(new DateOnly(2026, 11, 10), null));
        Assert.Null(PeriodMath.Previous(new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 10)));
    }
}
