using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Platform.Windows;

namespace AutomationPlatform.Tests;

public class TestPageTests
{
    private static readonly DateTimeOffset When = new(2026, 12, 30, 13, 39, 0, TimeSpan.FromHours(-3));

    [Fact]
    public void Etiqueta_traz_so_o_que_foi_lido_e_o_protocolo()
    {
        var label = TestPageContent.Label("Argox OS-214 plus series PPLA", "USB002", "Argox OS-214 plus series PPLA", "EC56A895", When, 152.4);

        Assert.False(label.Compact);
        Assert.Equal("Sua impressora está pronta.", label.Title);
        Assert.Equal([("Impressora", "Argox OS-214 plus series PPLA"), ("Porta", "USB002"), ("Driver", "Argox OS-214 plus series PPLA"),
            ("Impresso em", "30/12/2026 às 13:39")], label.Facts);
        Assert.Equal("EC56A895", label.Protocol);
        Assert.Contains("Abner Levino", label.Credit);
    }

    [Fact]
    public void Porta_e_driver_que_nao_foram_lidos_nao_aparecem()
    {
        var label = TestPageContent.Label("Argox", null, " ", null, When, 152.4);

        Assert.Equal(["Impressora", "Impresso em"], label.Facts.Select(f => f.Key));
        Assert.Null(label.Protocol);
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
    public void Code128_cada_simbolo_tem_11_modulos_e_nenhum_se_repete()
    {
        Assert.Equal(106, Code128.Patterns.Length);
        Assert.All(Code128.Patterns, p => Assert.Equal(11, p.Sum(c => c - '0')));
        Assert.Equal(Code128.Patterns.Length, Code128.Patterns.Distinct().Count());
        Assert.Equal(13, Code128.Stop.Sum(c => c - '0'));
    }

    [Fact]
    public void Code128_do_protocolo_tem_inicio_B_os_caracteres_e_o_verificador()
    {
        // Verificador conferido à mão: (104 + 1×37 + 2×35 + 3×21 + 4×22 + 5×33 + 6×24 + 7×25 + 8×21) mod 103 = 1014 mod 103 = 87.
        Assert.Equal([104, 37, 35, 21, 22, 33, 24, 25, 21, 87], Code128.Symbols("EC56A895"));
    }

    [Fact]
    public void Code128_comeca_e_termina_em_branco_e_tem_a_largura_da_norma()
    {
        var modules = Code128.Modules("EC56A895");

        Assert.Equal(2 * Code128.QuietZone + 11 * 10 + 13, modules.Length);
        Assert.All(modules.Take(Code128.QuietZone), m => Assert.False(m));
        Assert.True(modules[Code128.QuietZone]);   // o início B começa com barra
        Assert.All(modules.TakeLast(Code128.QuietZone), m => Assert.False(m));
    }

    [Fact]
    public void Code128_recusa_acento()
    {
        Assert.False(Code128.CanEncode("Ação"));
        Assert.Null(TestPageContent.Label("Argox", null, null, "Ação", When, 152.4).Protocol);
    }

    [Theory]
    [InlineData(101f, 152.4f)]
    [InlineData(100f, 50f)]
    public void A_previa_desenha_os_quatro_cantos(float width, float height)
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
