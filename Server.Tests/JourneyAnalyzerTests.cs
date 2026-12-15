using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Analysis;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Tests;

/// <summary>O analisador sem API nem banco: linhas do tempo montadas à mão, uma situação por teste.</summary>
public class JourneyAnalyzerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 14, 0, 0, TimeSpan.Zero);

    private static TimelineEntry At(double seconds, TimelineKind kind, string text, params (string Key, string Value)[] data) =>
        new(T0.AddSeconds(seconds), kind, text, data.ToDictionary(p => p.Key, p => p.Value));

    private static TimelineEntry Started(double s, string key, string label) => At(s, TimelineKind.StepStarted, label, ("step", key));
    private static TimelineEntry Finished(double s, string key, string text) =>
        At(s, TimelineKind.StepFinished, text, ("step", key), ("verdict", "Healthy"));
    private static TimelineEntry Asked(double s, string type, string text) => At(s, TimelineKind.Question, text, ("type", type));
    private static TimelineEntry Answered(double s, string type, string text, string answer) =>
        At(s, TimelineKind.Answer, text, ("type", type), ("answer", answer));
    private static TimelineEntry Interrupted(double s) => At(s, TimelineKind.Interrupted, "Sem resposta.");

    private static JourneyInput Input(int number, AutomationResult result, params TimelineEntry[] timeline) =>
        new(number, result, Reports.Make(timeline: timeline));

    [Theory]
    [InlineData(AutomationResult.Resolved, Destination.ResolvedByAutomation)]
    [InlineData(AutomationResult.NotResolved, Destination.ForwardedToSupport)]
    [InlineData(AutomationResult.Inconclusive, Destination.ForwardedToSupport)]
    [InlineData(AutomationResult.CancelledByUser, Destination.CancelledByUser)]
    [InlineData(AutomationResult.Abandoned, Destination.Abandoned)]
    [InlineData(AutomationResult.Failed, Destination.Failed)]
    public void O_destino_vem_so_do_resultado_da_automacao(AutomationResult result, Destination expected) =>
        Assert.Equal(expected, Destinations.Of(result));

    [Fact]
    public void Atendimento_sem_linha_do_tempo_fica_de_fora_da_jornada_mas_e_contado()
    {
        var analysis = JourneyAnalyzer.Analyze([
            Input(1, AutomationResult.Resolved, Started(0, "spooler", "Serviço de impressão"), Finished(2, "spooler", "ok")),
            Input(2, AutomationResult.NotResolved)]);

        Assert.Equal(2, analysis.Attendances);
        Assert.Equal(1, analysis.WithoutTimeline);
        Assert.Equal(1, Assert.Single(analysis.Steps).Arrived);
    }

    [Fact]
    public void Conta_quem_chegou_quem_seguiu_e_quem_parou_em_cada_passo()
    {
        var analysis = JourneyAnalyzer.Analyze([
            // 1: passa pelos dois passos e fecha.
            Input(1, AutomationResult.Resolved,
                Started(0, "spooler", "Serviço de impressão"), Finished(2, "spooler", "ok"),
                Started(3, "queue", "Fila"), Finished(5, "queue", "ok"),
                At(6, TimelineKind.Closing, "Fim")),
            // 2: termina o primeiro e fica parado no segundo (abandono).
            Input(2, AutomationResult.Abandoned,
                Started(0, "spooler", "Serviço de impressão"), Finished(2, "spooler", "ok"),
                Started(3, "queue", "Fila"), Interrupted(900)),
            // 3: cancelou logo depois do primeiro passo.
            Input(3, AutomationResult.CancelledByUser,
                Started(0, "spooler", "Serviço de impressão"), Finished(2, "spooler", "ok"))]);

        var spooler = analysis.Steps.Single(s => s.Key == "spooler");
        Assert.Equal(3, spooler.Arrived);
        Assert.Equal(2, spooler.Continued);   // o 3 terminou o passo e não houve mais nada depois
        Assert.Equal(1, spooler.StoppedHere); // o 3 cancelou com este como último lugar

        var queue = analysis.Steps.Single(s => s.Key == "queue");
        Assert.Equal(2, queue.Arrived);
        Assert.Equal(1, queue.Continued);     // só o 1 seguiu; o 2 foi interrompido
        Assert.Equal(1, queue.StoppedHere);
        Assert.Equal(["spooler", "queue"], analysis.Steps.Select(s => s.Key));
    }

    [Fact]
    public void O_tempo_mediano_so_aparece_com_cinco_amostras()
    {
        JourneyInput Quick(int n, double seconds) => Input(n, AutomationResult.Resolved,
            Started(0, "queue", "Fila"), Finished(seconds, "queue", "ok"));

        var few = JourneyAnalyzer.Analyze([Quick(1, 2), Quick(2, 4), Quick(3, 6), Quick(4, 8)]);
        var queueFew = few.Steps.Single();
        Assert.Equal(4, queueFew.Duration.Samples);
        Assert.Null(queueFew.Duration.MedianSeconds);

        var enough = JourneyAnalyzer.Analyze([Quick(1, 2), Quick(2, 4), Quick(3, 6), Quick(4, 8), Quick(5, 100)]);
        Assert.Equal(5, enough.Steps.Single().Duration.Samples);
        Assert.Equal(6, enough.Steps.Single().Duration.MedianSeconds);
    }

    [Fact]
    public void Pergunta_conta_respostas_e_o_tempo_ate_responder()
    {
        JourneyInput Person(int n, double wait, string label, string answer) => Input(n, AutomationResult.Resolved,
            Asked(10, "choose", "Qual impressora?"), Answered(10 + wait, "choose", label, answer));

        var analysis = JourneyAnalyzer.Analyze([
            Person(1, 3, "Epson", "epson"), Person(2, 5, "Epson", "epson"), Person(3, 7, "Elgin", "elgin"),
            Person(4, 9, "Epson", "epson"), Person(5, 11, "Epson", "epson")]);

        var question = Assert.Single(analysis.Questions);
        Assert.Equal("choose", question.Type);
        Assert.Equal("Qual impressora?", question.Text);
        Assert.Equal(5, question.Asked);
        Assert.Equal(5, question.Answered);
        Assert.Equal(7, question.ResponseTime.MedianSeconds);
        Assert.Equal([new AnswerCount("Epson", 4), new AnswerCount("Elgin", 1)], question.Answers);
    }

    [Fact]
    public void Pergunta_sem_resposta_e_onde_o_atendimento_parou()
    {
        var analysis = JourneyAnalyzer.Analyze([
            Input(1, AutomationResult.Abandoned,
                Started(0, "queue", "Fila"), Finished(2, "queue", "ok"),
                Asked(5, "physical", "Troque a bobina e ligue a impressora."), Interrupted(905))]);

        var question = Assert.Single(analysis.Questions);
        Assert.Equal("physical", question.Type);
        Assert.Equal(1, question.Asked);
        Assert.Equal(0, question.Answered);
        Assert.Equal(1, question.StoppedHere);
        Assert.Equal(0, analysis.Steps.Single().StoppedHere);
    }

    [Fact]
    public void Resposta_cancelar_conta_como_parada_na_propria_pergunta()
    {
        var analysis = JourneyAnalyzer.Analyze([
            Input(1, AutomationResult.CancelledByUser,
                Asked(5, "confirm", "Posso reiniciar o serviço?"), Answered(8, "confirm", "Não", "no"))]);

        var question = Assert.Single(analysis.Questions);
        Assert.Equal(1, question.Answered);
        Assert.Equal(1, question.StoppedHere);
        Assert.Equal([new AnswerCount("Não", 1)], question.Answers);
    }

    [Fact]
    public void Perguntas_de_confirmacao_se_agrupam_pela_acao_e_nao_pelo_texto()
    {
        TimelineEntry Confirm(double s, string text) =>
            At(s, TimelineKind.Question, text, ("type", "confirm"), ("action", "printing.restart-spooler"));

        var analysis = JourneyAnalyzer.Analyze([
            Input(1, AutomationResult.Resolved, Confirm(1, "Posso reiniciar o serviço na Elgin?")),
            Input(2, AutomationResult.Resolved, Confirm(1, "Posso reiniciar o serviço na Epson?"))]);

        Assert.Equal(2, Assert.Single(analysis.Questions).Asked);
    }

    [Fact]
    public void Narracao_e_nota_tecnica_nao_contam_como_lugar_onde_parou()
    {
        var analysis = JourneyAnalyzer.Analyze([
            Input(1, AutomationResult.Abandoned,
                Started(0, "queue", "Fila"),
                At(1, TimelineKind.Narration, "Estou olhando a fila."),
                At(2, TimelineKind.TechnicalNote, "3 trabalhos."),
                Interrupted(900))]);

        Assert.Equal(1, analysis.Steps.Single().StoppedHere);
    }

    [Fact]
    public void Quem_parou_num_passo_nao_conta_como_quem_seguiu_dele_mesmo_com_eventos_depois()
    {
        // Terminou o passo, o fluxo ainda registrou a causa, e a pessoa sumiu: parou ali, não seguiu.
        var analysis = JourneyAnalyzer.Analyze([
            Input(1, AutomationResult.Abandoned,
                Started(0, "driver", "Driver de impressão"), Finished(2, "driver", "ok"),
                At(3, TimelineKind.NoCauseFound, "Nenhuma causa."), Interrupted(900)),
            Input(2, AutomationResult.Resolved,
                Started(0, "driver", "Driver de impressão"), Finished(2, "driver", "ok"),
                At(3, TimelineKind.Closing, "Fim"))]);

        var driver = analysis.Steps.Single();
        Assert.Equal(2, driver.Arrived);
        Assert.Equal(1, driver.StoppedHere);
        Assert.Equal(1, driver.Continued);
    }
}
