using AutomationPlatform.Platform.Windows.Elevation;

namespace AutomationPlatform.Host.Desktop.Guided;

/// <summary>A porcentagem da tela "Corrigindo" e se ela está parada esperando o Windows.</summary>
/// <param name="Holding">true = o passo atual não tem como ser medido (o pnputil não diz quanto falta): a barra para e a tela explica.</param>
public sealed record ProgressPoint(int Percent, bool Holding);

/// <summary>
/// A porcentagem da instalação do driver, que só anda com trabalho de verdade: a extração conta os bytes gravados; assinatura,
/// fila e fim são marcos; a conferência conta as verificações. O pnputil não informa quanto falta, então a barra PARA nele
/// (<see cref="ProgressPoint.Holding"/>) em vez de inventar números. Sem WPF, para testar.
/// </summary>
public static class InstallProgress
{
    /// <param name="stage">O passo mais adiante que o executor já contou.</param>
    /// <param name="packageFraction">Quanto do pacote já foi extraído (0 a 1); null = não houve extração (o pacote já estava na pasta).</param>
    /// <param name="applied">A correção terminou (o quadro já recebeu o "corrigido").</param>
    /// <param name="checkedCount">Verificações já concluídas na conferência depois da correção.</param>
    /// <param name="expected">Quantas verificações a conferência tem; 0 = ainda não se sabe.</param>
    /// <param name="finished">A conferência terminou.</param>
    public static ProgressPoint Of(ActivityStage stage, double? packageFraction, bool applied, int checkedCount, int expected, bool finished)
    {
        if (finished) return new(100, false);
        if (applied)
            return new(90 + (expected > 0 ? (int)Math.Floor(10.0 * Math.Min(checkedCount, expected) / expected) : 0), false);
        return stage switch
        {
            ActivityStage.Package => new((int)Math.Floor(40 * (packageFraction ?? 0)), false),
            ActivityStage.Signature => new(42, false),
            ActivityStage.Install => new(45, true),
            ActivityStage.Queue => new(82, false),
            _ => new(90, false)
        };
    }
}
