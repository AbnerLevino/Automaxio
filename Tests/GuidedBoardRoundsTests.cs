using AutomationPlatform.Contracts;
using AutomationPlatform.Host.Desktop.Guided;

namespace AutomationPlatform.Tests;

/// <summary>As causas, as rodadas de verificação e o "corrigido agora" / "resolvido agora" do quadro.</summary>
public class GuidedBoardRoundsTests
{
    private static RankedCause Cause(string code, string step, string? printer = "Impressora X", string? action = "printing.printer.resume",
        CauseTreatment treatment = CauseTreatment.Fix, bool active = true, bool blocking = true) =>
        new(code, $"Título {code}", $"Descrição {code}", printer, action, treatment, step, blocking, active);

    private static void Round(GuidedBoard board, params (string Key, CheckVerdict Verdict, string Summary)[] steps)
    {
        foreach (var s in steps)
        {
            board.Apply(new StepStarted(s.Key, s.Key));
            board.Apply(new StepFinished(s.Key, s.Key, s.Verdict, s.Summary));
        }
    }

    private static (string, CheckVerdict, string) Bad(string key, string summary = "problema") => (key, CheckVerdict.Problem, summary);
    private static (string, CheckVerdict, string) Good(string key, string summary = "ok") => (key, CheckVerdict.Healthy, summary);
    private static (string, CheckVerdict, string) Unknown(string key) => (key, CheckVerdict.NotEvaluable, "não deu");

    // ---------- contagens ----------

    [Fact]
    public void As_contagens_separam_ok_problema_e_nao_deu_para_ver()
    {
        var board = new GuidedBoard();
        Round(board, Good("a"), Good("b"), Bad("c"), Unknown("d"), Good("e"));
        board.Apply(new StepStarted("f", "f"));

        var counts = board.Counts;

        Assert.Equal((2 + 1, 1, 1, 1), (counts.Healthy, counts.Problem, counts.NotEvaluable, counts.Running));
        Assert.Equal(6, counts.Total);
        Assert.True(board.IsVerifying);
    }

    [Fact]
    public void Detalhe_da_verificacao_chega_ao_quadro()
    {
        var board = new GuidedBoard();
        board.Apply(new StepStarted("spooler", "Serviço"));
        board.Apply(new StepFinished("spooler", "Serviço", CheckVerdict.Problem, "parado", new StepDetail("Get-CimInstance ...", "estado Stopped")));

        var detail = board.Steps.Single().Detail!;
        Assert.Equal("Get-CimInstance ...", detail.EquivalentCommand);
        Assert.Equal("estado Stopped", detail.ValueRead);
    }

    // ---------- causas ----------

    [Fact]
    public void O_ranking_guarda_as_causas_e_a_ativa()
    {
        var board = new GuidedBoard();
        Assert.False(board.HasRanking);

        Assert.True(board.Apply(new CausesRanked([
            Cause("A", "spooler", printer: null, action: "printing.spooler.restart"),
            Cause("B", "state", active: false)])));

        Assert.True(board.HasRanking);
        Assert.Equal(["A", "B"], board.Causes.Select(c => c.Code));
        Assert.Equal("A", board.ActiveCause!.Code);
        Assert.False(board.HasNoBlockingCause);
    }

    [Fact]
    public void Sem_causa_na_primeira_rodada_e_nao_encontrei_problema_e_nao_resolvido()
    {
        var board = new GuidedBoard();
        Round(board, Good("a"));
        board.Apply(new CausesRanked([]));

        Assert.True(board.NoCauseFound);
        Assert.False(board.ResolvedByReading);
        Assert.Null(board.ActiveCause);
    }

    [Fact]
    public void So_um_aviso_nao_conta_como_causa_que_impede_de_imprimir()
    {
        var board = new GuidedBoard();
        Round(board, Good("state"));
        board.Apply(new CausesRanked([Cause("EQUIPMENT_WARNING", "state", active: false, blocking: false, treatment: CauseTreatment.Support)]));

        Assert.True(board.NoCauseFound);
    }

    // ---------- depois de corrigir ----------

    private static GuidedBoard BoardWithPausedQueueFixed(bool programApplied)
    {
        var board = new GuidedBoard();
        Round(board, Good("spooler"), Bad("state", "A fila está pausada"), Good("queue"));
        board.Apply(new CausesRanked([Cause("PRINTER_PAUSED", "state")]));
        if (programApplied) board.Apply(new ActionApplied("printing.printer.resume", "Impressora X"));

        Round(board, Good("spooler"), Good("state", "Sem problema no estado"), Good("queue"));
        board.Apply(new CausesRanked([]));
        return board;
    }

    [Fact]
    public void Problema_que_o_programa_corrigiu_vira_corrigido_agora_com_o_antes_e_o_depois()
    {
        var board = BoardWithPausedQueueFixed(programApplied: true);

        var state = board.Steps.Single(s => s.Key == "state");
        Assert.Equal(StepChange.Corrected, state.Change);
        Assert.Equal("A fila está pausada", state.PreviousSummary);
        Assert.Equal("Sem problema no estado", state.Summary);
        Assert.Equal(["state"], board.CorrectedSteps.Select(s => s.Key));
    }

    [Fact]
    public void Problema_que_sumiu_sem_acao_do_programa_vira_resolvido_agora()
    {
        var board = BoardWithPausedQueueFixed(programApplied: false);

        Assert.Equal(StepChange.Resolved, board.Steps.Single(s => s.Key == "state").Change);
        Assert.Empty(board.CorrectedSteps);
    }

    [Fact]
    public void Verificacao_que_ja_estava_ok_nao_ganha_marca()
    {
        var board = BoardWithPausedQueueFixed(programApplied: true);

        Assert.All(board.Steps.Where(s => s.Key != "state"), s => Assert.Equal(StepChange.None, s.Change));
    }

    [Fact]
    public void A_acao_so_marca_a_verificacao_da_causa_dela()
    {
        var board = new GuidedBoard();
        Round(board, Bad("spooler", "parado"), Bad("state", "pausada"));
        board.Apply(new CausesRanked([
            Cause("SPOOLER_NOT_RUNNING", "spooler", printer: null, action: "printing.spooler.restart"),
            Cause("PRINTER_PAUSED", "state", active: false)]));
        board.Apply(new ActionApplied("printing.spooler.restart", null));

        Round(board, Good("spooler"), Good("state"));

        Assert.Equal(StepChange.Corrected, board.Steps.Single(s => s.Key == "spooler").Change);
        Assert.Equal(StepChange.Resolved, board.Steps.Single(s => s.Key == "state").Change);
    }

    [Fact]
    public void Depois_da_conferencia_sem_causa_a_leitura_do_computador_diz_que_esta_resolvido()
    {
        var board = BoardWithPausedQueueFixed(programApplied: true);

        Assert.True(board.IsRecheck);
        Assert.Equal(2, board.Round);
        Assert.True(board.ResolvedByReading);
        Assert.False(board.NoCauseFound);
    }

    [Fact]
    public void Problema_que_continua_depois_da_conferencia_nao_ganha_marca_nem_resolve()
    {
        var board = new GuidedBoard();
        Round(board, Bad("state", "pausada"));
        board.Apply(new CausesRanked([Cause("PRINTER_PAUSED", "state")]));
        board.Apply(new ActionApplied("printing.printer.resume", "Impressora X"));

        Round(board, Bad("state", "pausada ainda"));
        board.Apply(new CausesRanked([Cause("PRINTER_PAUSED", "state")]));

        Assert.Equal(StepChange.None, board.Steps.Single().Change);
        Assert.False(board.ResolvedByReading);
    }

    [Fact]
    public void A_nova_rodada_limpa_as_causas_ate_o_novo_cruzamento()
    {
        var board = new GuidedBoard();
        Round(board, Bad("state"));
        board.Apply(new CausesRanked([Cause("PRINTER_PAUSED", "state")]));

        board.Apply(new StepStarted("state", "state"));

        Assert.False(board.HasRanking);
        Assert.Empty(board.Causes);
    }

    [Fact]
    public void O_resultado_da_acao_fica_guardado_para_o_cartao_o_que_eu_fiz()
    {
        var board = new GuidedBoard();
        Round(board, Good("a"));
        var record = new ActionRecord
        {
            ActionId = "printing.printer.resume", DisplayName = "Retomar", Level = ActionLevel.N1, StartedAtUtc = DateTimeOffset.UnixEpoch,
            CompletedAtUtc = DateTimeOffset.UnixEpoch, Status = ActionStatus.Resolved, Confirmed = true, Summary = "retomada"
        };

        Assert.True(board.Apply(new ActionFinished(record)));

        Assert.Same(record, Assert.Single(board.Actions));
    }

    [Fact]
    public void Fluxo_sem_verificacoes_nao_pede_redesenho_quando_uma_acao_termina()
    {
        var board = new GuidedBoard();
        var record = new ActionRecord
        {
            ActionId = "x", DisplayName = "X", Level = ActionLevel.N1, StartedAtUtc = DateTimeOffset.UnixEpoch,
            CompletedAtUtc = DateTimeOffset.UnixEpoch, Status = ActionStatus.Resolved, Confirmed = true, Summary = "ok"
        };

        Assert.False(board.Apply(new ActionFinished(record)));
    }

    // ---------- o que foi aplicado ----------

    [Fact]
    public void Ate_a_primeira_correcao_nada_foi_mudado_e_depois_dela_deixa_de_valer()
    {
        var board = new GuidedBoard();
        Round(board, Bad("state"));
        board.Apply(new CausesRanked([Cause("PRINTER_PAUSED", "state")]));
        Assert.False(board.HasApplied);

        Assert.True(board.Apply(new ActionApplied("printing.printer.resume", "Impressora X")));

        Assert.True(board.HasApplied);
    }

    [Fact]
    public void A_acao_sabe_de_qual_verificacao_cuidou_na_rodada_de_conferencia()
    {
        var board = BoardWithPausedQueueFixed(programApplied: true);
        var record = new ActionRecord
        {
            ActionId = "printing.printer.resume", DisplayName = "Retomar", Level = ActionLevel.N1, PrinterName = "impressora x",
            StartedAtUtc = DateTimeOffset.UnixEpoch, CompletedAtUtc = DateTimeOffset.UnixEpoch, Status = ActionStatus.Resolved,
            Confirmed = true, Summary = "retomada"
        };

        var step = board.StepFor(record);

        Assert.Equal("state", step!.Key);
        Assert.Equal(StepChange.Corrected, step.Change);
    }

    [Fact]
    public void Acao_sem_verificacao_propria_como_a_pagina_de_teste_nao_tem_etapa()
    {
        var board = BoardWithPausedQueueFixed(programApplied: true);
        var record = new ActionRecord
        {
            ActionId = "printing.testpage.print", DisplayName = "Página de teste", Level = ActionLevel.N1, PrinterName = "Impressora X",
            StartedAtUtc = DateTimeOffset.UnixEpoch, CompletedAtUtc = DateTimeOffset.UnixEpoch, Status = ActionStatus.Resolved,
            Confirmed = true, Summary = "enviada"
        };

        Assert.Null(board.StepFor(record));
    }

    // ---------- o fim da rodada ----------

    [Fact]
    public void Entre_uma_verificacao_e_a_proxima_a_rodada_ainda_nao_terminou()
    {
        var board = new GuidedBoard();
        board.Apply(new StepStarted("a", "A", Total: 3));
        board.Apply(new StepFinished("a", "A", CheckVerdict.Healthy, "ok"));

        Assert.Equal(3, board.ExpectedSteps);
        Assert.True(board.IsVerifying, "falta começar a segunda e a terceira");

        board.Apply(new StepStarted("b", "B", Total: 3));
        board.Apply(new StepFinished("b", "B", CheckVerdict.Healthy, "ok"));
        board.Apply(new StepStarted("c", "C", Total: 3));
        board.Apply(new StepFinished("c", "C", CheckVerdict.Healthy, "ok"));

        Assert.False(board.IsVerifying);
    }

    [Fact]
    public void Sem_o_total_informado_a_rodada_so_esta_verificando_enquanto_alguma_roda()
    {
        var board = new GuidedBoard();
        board.Apply(new StepStarted("a", "A"));
        Assert.True(board.IsVerifying);

        board.Apply(new StepFinished("a", "A", CheckVerdict.Healthy, "ok"));
        Assert.False(board.IsVerifying);
    }
}
