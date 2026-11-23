using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Ingestion;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Tests;

public class ReportFactsTests
{
    [Theory]
    [InlineData(FlowResult.Resolved, AutomationResult.Resolved, SupportStatus.ClosedAutomatically)]
    [InlineData(FlowResult.NotResolved, AutomationResult.NotResolved, SupportStatus.AwaitingSupport)]
    [InlineData(FlowResult.Inconclusive, AutomationResult.Inconclusive, SupportStatus.AwaitingSupport)]
    [InlineData(FlowResult.Cancelled, AutomationResult.CancelledByUser, SupportStatus.CancelledByUser)]
    [InlineData(FlowResult.Abandoned, AutomationResult.Abandoned, SupportStatus.AwaitingSupport)]
    public void Fechamento_do_fluxo_define_o_resultado_e_a_situacao_inicial(FlowResult closing, AutomationResult result, SupportStatus status)
    {
        var facts = ReportFacts.From(Reports.Make(closing));

        Assert.Equal(result, facts.Result);
        Assert.Equal(status, ReportFacts.InitialStatus(facts.Result));
    }

    [Theory]
    [InlineData(ExecutionStatus.Failed)]
    [InlineData(ExecutionStatus.TimedOut)]
    [InlineData(ExecutionStatus.PermissionDenied)]
    public void Falha_de_execucao_vira_falhou_e_vai_para_a_fila(ExecutionStatus execution)
    {
        var facts = ReportFacts.From(Reports.Make(result: null, execution: execution));

        Assert.Equal(AutomationResult.Failed, facts.Result);
        Assert.Equal(SupportStatus.AwaitingSupport, ReportFacts.InitialStatus(facts.Result));
    }

    [Fact]
    public void Cancelado_sem_fechamento_e_abandono_e_concluido_sem_fechamento_e_inconclusivo()
    {
        Assert.Equal(AutomationResult.Abandoned, ReportFacts.From(Reports.Make(result: null, execution: ExecutionStatus.Cancelled)).Result);
        Assert.Equal(AutomationResult.Inconclusive, ReportFacts.From(Reports.Make(result: null)).Result);
    }

    [Fact]
    public void Impressora_da_causa_vem_antes_de_tudo()
    {
        var report = Reports.Make(printer: "Epson TM-T20") with
        {
            Actions = [Action("Outra Impressora")]
        };

        Assert.Equal("Epson TM-T20", ReportFacts.From(report).PrinterName);
    }

    [Fact]
    public void Sem_causa_vale_a_impressora_que_o_usuario_escolheu()
    {
        var timeline = new List<TimelineEntry>
        {
            Entry(TimelineKind.PrintersFound, ("physical", "A | B"), ("default", "A")),
            Entry(TimelineKind.Question, ("type", "choose")),
            Entry(TimelineKind.Answer, ("type", "choose"), ("answer", "B")),
            Entry(TimelineKind.NoCauseFound)
        };

        var facts = ReportFacts.From(Reports.Make(timeline: timeline, causeCode: null));

        Assert.Equal("B", facts.PrinterName);
        Assert.Equal("Nenhuma causa encontrada", facts.CauseTitle);
        Assert.Null(facts.CauseCode);
    }

    [Fact]
    public void Nao_sei_qual_nao_conta_como_escolha_e_cai_na_impressora_padrao_fisica()
    {
        var timeline = new List<TimelineEntry>
        {
            Entry(TimelineKind.PrintersFound, ("physical", "A | B"), ("default", "B")),
            Entry(TimelineKind.Answer, ("type", "choose"), ("answer", "*"))
        };

        Assert.Equal("B", ReportFacts.From(Reports.Make(timeline: timeline)).PrinterName);
    }

    [Fact]
    public void Varias_fisicas_sem_padrao_fisico_e_sem_escolha_nao_inventa_impressora()
    {
        var timeline = new List<TimelineEntry>
        {
            Entry(TimelineKind.PrintersFound, ("physical", "A | B"), ("default", "Microsoft Print to PDF"))
        };

        Assert.Null(ReportFacts.From(Reports.Make(timeline: timeline)).PrinterName);
    }

    [Fact]
    public void Sem_causa_e_sem_escolha_vale_a_impressora_que_recebeu_a_correcao()
    {
        var report = Reports.Make(timeline: [Entry(TimelineKind.PrintersFound, ("physical", "A | B"))]) with { Actions = [Action("A")] };

        Assert.Equal("A", ReportFacts.From(report).PrinterName);
    }

    private static TimelineEntry Entry(TimelineKind kind, params (string, string?)[] data) =>
        new(DateTimeOffset.UnixEpoch, kind, kind.ToString(), Reports.Data(data));

    private static ActionRecord Action(string printer) => new()
    {
        ActionId = "printing.printer.resume", DisplayName = "Retomar", Level = ActionLevel.N1, PrinterName = printer,
        StartedAtUtc = DateTimeOffset.UnixEpoch, CompletedAtUtc = DateTimeOffset.UnixEpoch,
        Status = ActionStatus.Resolved, Confirmed = true, Summary = "ok"
    };
}
