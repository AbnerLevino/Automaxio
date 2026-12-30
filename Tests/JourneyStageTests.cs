using AutomationPlatform.Contracts;
using AutomationPlatform.Host.Desktop.Guided;

namespace AutomationPlatform.Tests;

/// <summary>A trilha de etapas do "Impressora não imprime": em que etapa o atendimento está.</summary>
public class JourneyStageTests
{
    private static RankedCause Cause(bool blocking = true) =>
        new("PRINTER_NOT_INSTALLED", "Falta o driver", "x", "Argox", "printing.driver.install.argox", CauseTreatment.Fix, "device", blocking, blocking);

    private static GuidedBoard Verified(params RankedCause[] causes)
    {
        var board = new GuidedBoard();
        board.Apply(new StepStarted("spooler", "Serviço de impressão", 1));
        board.Apply(new StepFinished("spooler", "Serviço de impressão", CheckVerdict.Healthy, "ok"));
        board.Apply(new CausesRanked(causes));
        return board;
    }

    [Fact]
    public void Antes_de_qualquer_verificacao_e_escolher()
    {
        Assert.Equal(JourneyStage.Choose, JourneyStages.Of(null, testing: false, finished: false));
        Assert.Equal(JourneyStage.Choose, JourneyStages.Of(new GuidedBoard(), testing: false, finished: false));
    }

    [Fact]
    public void Verificacao_rodando_e_verificar()
    {
        var board = new GuidedBoard();
        board.Apply(new StepStarted("spooler", "Serviço de impressão", 7));

        Assert.Equal(JourneyStage.Verify, JourneyStages.Of(board, testing: false, finished: false));
    }

    [Fact]
    public void Causa_a_corrigir_e_corrigir_e_continua_assim_enquanto_a_correcao_e_conferida()
    {
        var board = Verified(Cause());
        Assert.Equal(JourneyStage.Fix, JourneyStages.Of(board, testing: false, finished: false));

        board.Apply(new ActionApplied("printing.driver.install.argox", null));
        board.Apply(new StepStarted("spooler", "Serviço de impressão", 7));
        Assert.Equal(JourneyStage.Fix, JourneyStages.Of(board, testing: false, finished: false));
    }

    [Fact]
    public void Sem_causa_vai_direto_ao_teste()
    {
        Assert.Equal(JourneyStage.Test, JourneyStages.Of(Verified(), testing: false, finished: false));
    }

    [Fact]
    public void Pagina_de_teste_e_fim_valem_mais_que_o_quadro()
    {
        var board = Verified(Cause());

        Assert.Equal(JourneyStage.Test, JourneyStages.Of(board, testing: true, finished: false));
        Assert.Equal(JourneyStage.Conclude, JourneyStages.Of(board, testing: true, finished: true));
    }
}
