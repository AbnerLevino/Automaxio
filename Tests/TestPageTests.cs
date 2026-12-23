using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Platform.Windows;

namespace AutomationPlatform.Tests;

public class TestPageTests
{
    [Fact]
    public void Pagina_de_teste_tem_tres_linhas_curtas_com_a_fila_e_a_hora()
    {
        var lines = TestPageContent.Lines("Argox OS-214 plus series PPLA", new DateTimeOffset(2026, 12, 23, 14, 5, 0, TimeSpan.FromHours(-3)));

        Assert.Equal(["Automaxion - teste de impressão", "Impressora: Argox OS-214 plus series PPLA", "23/12/2026 14:05"], lines);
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
