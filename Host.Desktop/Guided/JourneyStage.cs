namespace AutomationPlatform.Host.Desktop.Guided;

/// <summary>As cinco etapas da trilha do "Impressora não imprime" (Escolher → Verificar → Corrigir → Testar → Concluir).</summary>
public enum JourneyStage { Choose, Verify, Fix, Test, Conclude }

/// <summary>Em que etapa o atendimento está, só pelo que o quadro e a tela já sabem. Sem WPF, para testar.</summary>
public static class JourneyStages
{
    public static IReadOnlyList<(JourneyStage Stage, string Label)> All { get; } =
    [
        (JourneyStage.Choose, "Escolher"), (JourneyStage.Verify, "Verificar"), (JourneyStage.Fix, "Corrigir"),
        (JourneyStage.Test, "Testar"), (JourneyStage.Conclude, "Concluir")
    ];

    /// <param name="testing">A tela está oferecendo ou perguntando da página de teste (fechamento ou cartão da impressora).</param>
    /// <param name="finished">A conversa do fim já abriu (conclusão, avaliação).</param>
    public static JourneyStage Of(GuidedBoard? board, bool testing, bool finished)
    {
        if (finished) return JourneyStage.Conclude;
        if (testing) return JourneyStage.Test;
        if (board is null || (board.Steps.Count == 0 && !board.HasRanking)) return JourneyStage.Choose;
        if (board.HasApplied) return JourneyStage.Fix;
        if (board.IsVerifying || !board.HasRanking) return JourneyStage.Verify;
        return board.NoCauseFound ? JourneyStage.Test : JourneyStage.Fix;
    }
}
