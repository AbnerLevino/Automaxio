using System.Windows;
using System.Windows.Controls;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Host.Desktop.Guided;
using AutomationPlatform.Host.Desktop.Rendering;
using AutomationPlatform.Platform.Windows;

namespace AutomationPlatform.Tests;

/// <summary>
/// Desenha o quadro DE VERDADE (WPF, numa thread própria) com os eventos de um atendimento de demonstração. Um erro de
/// desenho não aparece nos outros testes e, na janela, fica engolido: o clique em "Impressora não imprime" parece congelar.
/// </summary>
[Collection(WpfCollection.Name)]
public class VerificationViewRenderTests
{
    /// <summary>Roda <paramref name="body"/> numa thread STA com o tema carregado; devolve o texto de tudo que ficou desenhado.</summary>
    private static string Draw(string scenario, bool onlyFirstDraw = false, bool stopAtFirstStep = false)
    {
        string text = "";
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = Application.Current ?? new Application();
                if (!app.Resources.MergedDictionaries.Any())
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri("pack://application:,,,/AutomationPlatform.Host.Desktop;component/Theme.xaml") });

                var demo = DemoPrintingProvider.Create(scenario)!;
                var events = new EventLog();
                var scenarioUnderTest = NotPrintingScenario.Create(demo, demo, demo);
                // O fluxo lê primeiro a lista (modelo de cada fila) e só depois verifica; a tela precisa aguentar os dois momentos.
                scenarioUnderTest.ListPrintersAsync(new NullDiagnosticProgress(), events, CancellationToken.None).GetAwaiter().GetResult();
                if (!stopAtFirstStep)
                    scenarioUnderTest.AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None, events).GetAwaiter().GetResult();

                var view = new VerificationView();   // o quadro ainda vazio (board nulo) já é desenhado aqui
                var board = new GuidedBoard();
                if (!onlyFirstDraw)
                    foreach (var e in events.Events.TakeWhile(x => !stopAtFirstStep || x is not StepStarted))
                        if (board.Apply(e)) view.Update(board);
                text = string.Join("\n", Texts(view.Root));
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(error is null, error?.ToString());
        return text;
    }

    private static IEnumerable<string> Texts(DependencyObject root)
    {
        if (root is TextBlock { Text.Length: > 0 } tb) yield return tb.Text;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var t in Texts(child)) yield return t;
    }

    [Fact]
    public void O_quadro_vazio_desenha_sem_erro_antes_de_qualquer_evento() => Draw("tudo-ok", onlyFirstDraw: true);

    [Fact]
    public void Modelo_identificado_aparece_escrito_na_tela_e_nao_so_no_ver_mais()
    {
        var text = Draw("usb-identificada");

        Assert.Contains("Impressora ligada por USB", text);
        Assert.Contains("HP LaserJet Pro M404", text);
        Assert.Contains("Lido do USB", text);
        Assert.Contains("ID que a própria impressora envia", text);
    }

    [Fact]
    public void Antes_da_primeira_verificacao_o_modelo_ja_esta_na_tela()
    {
        var text = Draw("usb-identificada", stopAtFirstStep: true);

        Assert.Contains("HP LaserJet Pro M404", text);
        Assert.DoesNotContain("Verifiquei", text);
    }

    [Fact]
    public void Nao_identificada_tambem_aparece_com_o_motivo()
    {
        var text = Draw("usb-nao-identificada");

        Assert.Contains("Modelo não identificado", text);
        Assert.Contains("Não consegui identificar o modelo pelo USB", text);
    }

    [Fact]
    public void Fila_de_outro_modelo_aparece_como_aviso_com_o_driver()
    {
        var text = Draw("usb-fila-diferente");

        Assert.Contains("Confira o driver", text);
        Assert.Contains("EPSON TM-T20X Receipt", text);
    }

    [Theory]
    [InlineData("usb-serial", "Modelo não identificado")]
    [InlineData("usb-sem-driver", "sem driver ou com erro")]
    [InlineData("tudo-ok", "Impressora ligada por USB")]
    [InlineData("varias", "Impressora ligada por USB")]
    [InlineData("pausada", "Impressora ligada por USB")]
    [InlineData("sem-impressora", "Verifiquei")]
    public void Os_outros_cenarios_desenham_sem_erro(string scenario, string expected) =>
        Assert.Contains(expected, Draw(scenario));
}
