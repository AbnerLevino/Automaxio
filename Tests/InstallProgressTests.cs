using AutomationPlatform.Host.Desktop.Guided;
using AutomationPlatform.Platform.Windows.Elevation;

namespace AutomationPlatform.Tests;

/// <summary>A porcentagem da instalação do driver só anda com trabalho medido e para onde o Windows não informa.</summary>
public class InstallProgressTests
{
    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.5, 20)]
    [InlineData(1.0, 40)]
    public void A_extracao_vai_ate_40_pelos_bytes_gravados(double fraction, int percent)
    {
        Assert.Equal(new ProgressPoint(percent, false), InstallProgress.Of(ActivityStage.Package, fraction, false, 0, 0, false));
    }

    [Fact]
    public void Sem_extracao_o_pacote_comeca_do_zero_sem_inventar()
    {
        Assert.Equal(0, InstallProgress.Of(ActivityStage.Package, null, false, 0, 0, false).Percent);
    }

    [Fact]
    public void No_pnputil_a_barra_para_porque_o_Windows_nao_diz_quanto_falta()
    {
        var point = InstallProgress.Of(ActivityStage.Install, 1, false, 0, 0, false);

        Assert.Equal(45, point.Percent);
        Assert.True(point.Holding);
    }

    [Fact]
    public void A_porcentagem_nunca_volta_conforme_os_passos_avancam()
    {
        var percents = new[]
        {
            InstallProgress.Of(ActivityStage.Package, 1, false, 0, 0, false).Percent,
            InstallProgress.Of(ActivityStage.Signature, 1, false, 0, 0, false).Percent,
            InstallProgress.Of(ActivityStage.Install, 1, false, 0, 0, false).Percent,
            InstallProgress.Of(ActivityStage.Queue, 1, false, 0, 0, false).Percent,
            InstallProgress.Of(ActivityStage.Done, 1, false, 0, 0, false).Percent,
            InstallProgress.Of(ActivityStage.Done, 1, true, 0, 7, false).Percent,
            InstallProgress.Of(ActivityStage.Done, 1, true, 7, 7, false).Percent,
            InstallProgress.Of(ActivityStage.Done, 1, true, 7, 7, true).Percent
        };

        Assert.Equal(percents.OrderBy(p => p), percents);
        Assert.Equal(100, percents[^1]);
    }

    [Theory]
    [InlineData(0, 90)]
    [InlineData(3, 94)]
    [InlineData(7, 100)]
    public void A_conferencia_conta_cada_verificacao(int done, int percent)
    {
        Assert.Equal(percent, InstallProgress.Of(ActivityStage.Done, 1, true, done, 7, false).Percent);
    }
}
