using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AutomationPlatform.Contracts;
using AutomationPlatform.Host.Desktop.Guided;
using AutomationPlatform.Host.Desktop.Rendering;

namespace AutomationPlatform.Tests;

/// <summary>
/// O cartão "Sua impressora está no Windows" desenhado DE VERDADE (WPF, numa thread STA): o que é editável, o que é só leitura,
/// o "Salvar alterações" que só liga quando algo muda, o aviso de administrador antes de salvar e o que cada botão responde.
/// </summary>
[Collection(WpfCollection.Name)]
public class PrinterCardViewTests
{
    private static readonly InstalledPrinterCard Card = new(
        "Argox OS-214 plus series PPLA", "Argox OS-214 plus", "USB002", "Argox OS-214 plus series PPLA", IsDefault: false, RenameNeedsAdministrator: false);

    private static void OnSta(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = Application.Current ?? new Application();
                if (!app.Resources.MergedDictionaries.Any())
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri("pack://application:,,,/AutomationPlatform.Host.Desktop;component/Theme.xaml") });
                body();
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(error is null, error?.ToString());
    }

    private static T Find<T>(DependencyObject root, string id) where T : DependencyObject =>
        All(root).OfType<T>().Single(e => AutomationProperties.GetAutomationId(e) == id);

    private static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var d in All(child)) yield return d;
    }

    private static IEnumerable<string> Texts(DependencyObject root) => All(root).OfType<TextBlock>().Select(t => t.Text);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void Salvar_so_liga_quando_algo_muda_e_responde_com_o_que_foi_digitado()
    {
        OnSta(() =>
        {
            var view = new VerificationView();
            var reply = view.AskPrinterCardAsync(Card, CancellationToken.None);
            var save = Find<Button>(view.Root, "printer-card-save");
            var name = Find<TextBox>(view.Root, "printer-card-name");

            Assert.False(save.IsEnabled);
            name.Text = "Etiquetas da loja";
            Assert.True(save.IsEnabled);
            name.Text = Card.Name + "  ";   // só espaço a mais não é mudança
            Assert.False(save.IsEnabled);
            Find<CheckBox>(view.Root, "printer-card-default").IsChecked = true;
            Assert.True(save.IsEnabled);

            name.Text = "Etiquetas da loja";
            Click(save);
            Assert.True(reply.IsCompleted);
            Assert.Equal(new PrinterCardReply(PrinterCardCommand.Save, "Etiquetas da loja", MakeDefault: true), reply.Result);
        });
    }

    [Fact]
    public void Modelo_porta_e_driver_aparecem_so_para_ler()
    {
        OnSta(() =>
        {
            var view = new VerificationView();
            _ = view.AskPrinterCardAsync(Card, CancellationToken.None);
            var texts = Texts(view.Root).ToList();

            Assert.Contains("Sua impressora está no Windows", texts);
            Assert.Contains("Modelo: Argox OS-214 plus", texts);
            Assert.Contains("Porta: USB002", texts);
            Assert.Contains("Driver: Argox OS-214 plus series PPLA", texts);
            Assert.Single(All(view.Root).OfType<TextBox>());   // só o nome é caixa de edição
        });
    }

    [Fact]
    public void Aviso_de_administrador_aparece_antes_de_salvar()
    {
        OnSta(() =>
        {
            var view = new VerificationView();
            _ = view.AskPrinterCardAsync(Card with { RenameNeedsAdministrator = true }, CancellationToken.None);

            Assert.Contains("Mudar o nome vai pedir a aprovação de um administrador.", Texts(view.Root));
        });
    }

    [Fact]
    public void Ja_padrao_fica_marcado_e_travado()
    {
        OnSta(() =>
        {
            var view = new VerificationView();
            _ = view.AskPrinterCardAsync(Card with { IsDefault = true, WindowsManagesDefault = true }, CancellationToken.None);
            var box = Find<CheckBox>(view.Root, "printer-card-default");

            Assert.True(box.IsChecked);
            Assert.False(box.IsEnabled);
            Assert.Contains("Já é a impressora padrão.", Texts(view.Root));
            Assert.Contains("O Windows está escolhendo a impressora padrão sozinho e pode trocá-la depois.", Texts(view.Root));
        });
    }

    [Fact]
    public void Mensagem_da_ultima_tentativa_aparece_no_cartao()
    {
        OnSta(() =>
        {
            var view = new VerificationView();
            _ = view.AskPrinterCardAsync(Card with { Message = "Já existe outra impressora com esse nome.", MessageIsError = true }, CancellationToken.None);

            Assert.Contains("Já existe outra impressora com esse nome.", Texts(view.Root));
        });
    }

    [Fact]
    public void Pagina_de_teste_leva_o_nome_atual_e_continuar_segue()
    {
        OnSta(() =>
        {
            var view = new VerificationView();
            var reply = view.AskPrinterCardAsync(Card with { Name = "Etiquetas" }, CancellationToken.None);
            var testPage = Find<Button>(view.Root, "printer-card-testpage");

            Assert.Equal("Imprimir etiqueta de teste", testPage.Content);   // a Argox é de etiqueta
            Click(testPage);
            Assert.Equal(PrinterCardCommand.PrintTestPage, reply.Result.Command);

            var again = view.AskPrinterCardAsync(Card, CancellationToken.None);
            Click(Find<Button>(view.Root, "printer-card-continue"));
            Assert.Equal(PrinterCardReply.Close, again.Result);
        });
    }

    private static RankedCause Cause(string code, bool active = true) =>
        new(code, $"Causa {code}", "descrição", "Argox", "acao", CauseTreatment.Fix, "printer-state", IsBlocking: true, IsActive: active);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resposta_da_causa_so_aparece_sob_a_mesma_causa(bool sameCause)
    {
        // Defeito visto na janela: "Você respondeu: Sim, pode fazer" da instalação aparecia sob a causa NOVA (padrão virtual).
        OnSta(() =>
        {
            var view = new VerificationView();
            var board = new GuidedBoard();
            board.Apply(new CausesRanked([Cause("PRINTER_NOT_INSTALLED")]));
            view.Update(board);

            var answer = view.AskAsync(QuestionSlot.Cause, "Posso instalar?", [new ChatButton<bool>("Sim, pode fazer", true, Primary: true)], CancellationToken.None);
            Click(All(view.Root).OfType<Button>().Single(b => (string)b.Content == "Sim, pode fazer"));
            Assert.True(answer.Result);
            Assert.Contains("Você respondeu: Sim, pode fazer", Texts(view.Root));

            board.Apply(new CausesRanked([sameCause ? Cause("PRINTER_NOT_INSTALLED") : Cause("DEFAULT_IS_VIRTUAL")]));
            view.Update(board);

            Assert.Equal(sameCause, Texts(view.Root).Contains("Você respondeu: Sim, pode fazer"));
        });
    }

    [Fact]
    public void Regra_do_salvar_sem_janela()
    {
        Assert.False(PrinterCardForm.HasChanges(Card, Card.Name, makeDefault: false));
        Assert.True(PrinterCardForm.HasChanges(Card, "Outra", makeDefault: false));
        Assert.True(PrinterCardForm.HasChanges(Card, "", makeDefault: false));   // vazio é mudança: o fluxo recusa com o motivo
        Assert.False(PrinterCardForm.HasChanges(Card with { IsDefault = true }, Card.Name, makeDefault: true));
    }
}
