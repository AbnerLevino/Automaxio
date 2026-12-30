using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Platform.Windows;

namespace AutomationPlatform.Tests;

public class TestPageTests
{
    private static readonly DateTimeOffset When = new(2026, 12, 30, 13, 39, 0, TimeSpan.FromHours(-3));

    [Fact]
    public void Etiqueta_traz_so_o_que_foi_lido_o_protocolo_e_a_assinatura()
    {
        var label = TestPageContent.Label("Argox OS-214 plus series PPLA", "USB002", "Argox OS-214 plus series PPLA", "EC56A895", When, 152.4);

        Assert.False(label.Compact);
        Assert.Equal("Sua impressora está pronta.", label.Title);
        Assert.Equal([("Impressora", "Argox OS-214 plus series PPLA"), ("Porta", "USB002"), ("Driver", "Argox OS-214 plus series PPLA"),
            ("Impresso em", "30/12/2026 às 13:39"), ("Protocolo", "EC56A895")], label.Facts);
        Assert.Equal("criado por Abner Levino · Arktall", label.Signature);
    }

    [Fact]
    public void Porta_driver_e_protocolo_que_nao_existem_nao_aparecem()
    {
        var label = TestPageContent.Label("Argox", null, " ", null, When, 152.4);

        Assert.Equal(["Impressora", "Impresso em"], label.Facts.Select(f => f.Key));
    }

    [Theory]
    [InlineData(50.8, true)]
    [InlineData(69.9, true)]
    [InlineData(70, false)]
    [InlineData(152.4, false)]
    public void Rolo_baixo_sai_a_etiqueta_compacta(double heightMm, bool compact)
    {
        Assert.Equal(compact, TestPageContent.Label("Argox", "USB002", null, "EC56A895", When, heightMm).Compact);
    }

    [Fact]
    public void Simbolo_do_autor_e_lido_inteiro_do_svg()
    {
        var speaker = AuthorMark.Parse(AuthorMark.Speaker);

        Assert.Equal(AuthorMark.Kind.Move, speaker[0].Kind);
        Assert.Equal((48d, 111d), speaker[0].To);
        Assert.Equal((78d, 111d), speaker[1].To);   // H78 mantém o Y
        Assert.Equal(AuthorMark.Kind.Close, speaker[^1].Kind);
        Assert.Equal(4, speaker.Count(s => s.Kind == AuthorMark.Kind.Quad));
        Assert.Equal(5, AuthorMark.Parse(AuthorMark.Outline).Count);
        Assert.All(AuthorMark.Parse(AuthorMark.LowerBar).Select(s => s.To), p => Assert.InRange(p.X, 0, AuthorMark.Grid));
    }

    [Fact]
    public void Comando_de_caminho_desconhecido_e_recusado()
    {
        Assert.Throws<FormatException>(() => AuthorMark.Parse("M0 0 C1 1 2 2 3 3"));
    }

    [Theory]
    [InlineData(101f, 152.4f)]
    [InlineData(100f, 50f)]
    public void A_previa_desenha_os_quatro_cantos_e_o_simbolo(float width, float height)
    {
        var label = TestPageContent.Label("Argox OS-214 plus series PPLA", "USB002", "Argox OS-214 plus series PPLA", "EC56A895", When, height);
        using var image = TestLabelRenderer.Preview(label, width, height);

        // Os cantos da moldura (0,6 mm da borda) saem pretos: é o que a pessoa confere no papel.
        var at = (int)Math.Round(0.6 / 25.4 * 203);
        foreach (var (x, y) in new[] { (at, at), (image.Width - 1 - at, at), (at, image.Height - 1 - at), (image.Width - 1 - at, image.Height - 1 - at) })
            Assert.True(image.GetPixel(x, y).GetBrightness() < 0.5f, $"canto ({x},{y}) em branco");
    }

    /// <summary>Com AUTOMAXION_PREVIEW_DIR, grava a prévia das duas etiquetas em PNG (para olhar sem gastar etiqueta).</summary>
    [Fact]
    public void Grava_a_previa_quando_pedido()
    {
        if (Environment.GetEnvironmentVariable("AUTOMAXION_PREVIEW_DIR") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        foreach (var (name, width, height) in new[] { ("completa-101x152", 101f, 152.4f), ("compacta-100x50", 100f, 50f) })
        {
            var label = TestPageContent.Label("Argox OS-214 plus series PPLA", "USB002", "Argox OS-214 plus series PPLA", "EC56A895", When, height);
            using var image = TestLabelRenderer.Preview(label, width, height);
            image.Save(Path.Combine(folder, $"etiqueta-{name}.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    [Fact]
    public void Codigo_5_diz_acesso_negado_sem_ponto_duplicado()
    {
        var text = PrintErrors.Describe(5);

        Assert.Equal("o Windows recusou a impressão (código 5: acesso negado).", text);
        Assert.DoesNotContain("..", text);
    }

    [Fact]
    public void Codigo_desconhecido_traz_o_numero_e_o_texto_do_windows()
    {
        var text = PrintErrors.Describe(87);

        Assert.StartsWith("o Windows respondeu com o código 87: ", text);
        Assert.EndsWith(".", text);
        Assert.DoesNotContain("..", text);
    }

    [Fact]
    public void Fila_que_nao_existe_nao_imprime_e_diz_qual()
    {
        var result = TestPagePrinter.Print("Fila que não existe " + Guid.NewGuid().ToString("N"), DateTimeOffset.Now);

        Assert.False(result.Succeeded);
        Assert.StartsWith("não encontrei a impressora", result.Detail);
    }

    [Fact]
    public void Comando_equivalente_da_pagina_de_teste_e_um_documento_comum_na_fila()
    {
        Assert.Equal("\"Automaxion - página de teste\" | Out-Printer -Name 'Fila d''A'",
            EquivalentCommands.For(PrinterActionIds.PrintTestPage, "Fila d'A"));
    }

    [Fact]
    public void Oferta_avisa_que_gasta_folha_ou_etiqueta()
    {
        var text = new PrintTestPageAction(new FakePrintSystemProvider(), new NoControl()).DescribeForConfirmation(new("Argox"));

        Assert.EndsWith("vai gastar uma folha (ou uma etiqueta).", text);
    }

    private sealed class NoControl : IPrinterControl
    {
        public Task<ControlResult> ResumeAsync(string printerName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ControlResult> PrintTestPageAsync(string printerName, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
