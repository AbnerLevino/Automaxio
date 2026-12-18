using System.Text;
using AutomationPlatform.Contracts;

namespace AutomationPlatform.Server.Tests;

public class CsvExportTests
{
    [Theory]
    [InlineData("CAIXA-01", "CAIXA-01")]
    [InlineData("Loja; Centro", "\"Loja; Centro\"")]
    [InlineData("Ela disse \"oi\"", "\"Ela disse \"\"oi\"\"\"")]
    [InlineData("duas\nlinhas", "\"duas\nlinhas\"")]
    [InlineData("", "")]
    public void Campo_ganha_aspas_so_quando_precisa(string value, string expected) =>
        Assert.Equal(expected, AutomationPlatform.Server.Api.Tickets.CsvExport.Field(value));

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+cmd")]
    [InlineData("-2")]
    [InlineData("@SOMA(A1)")]
    public void Texto_que_o_excel_executaria_como_formula_ganha_apostrofo(string value) =>
        Assert.Equal("'" + value, AutomationPlatform.Server.Api.Tickets.CsvExport.Field(value));

    [Fact]
    public async Task Exportar_traz_o_recorte_filtrado_com_bom_e_sem_texto_livre()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, machine: "CAIXA-01", rating: 5));
        await painel.SendOkAsync(Reports.Make(FlowResult.NotResolved, machine: "=EVIL()"));
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, machine: "CAIXA-03") with
        {
            Feedback = new ServiceFeedback(4, "Meu telefone é 11 99999-0000")
        });

        using var http = painel.CreateClient();
        var response = await http.GetAsync("/api/chamados/exportar?destino=ResolvedByAutomation");
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync();
        var text = Encoding.UTF8.GetString(bytes);

        Assert.StartsWith("text/csv", response.Content.Headers.ContentType!.ToString());
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes.Take(3));
        Assert.Contains("attachment", response.Content.Headers.ContentDisposition!.ToString());
        Assert.StartsWith("﻿Número;Início;Cliente;", text);
        Assert.Contains("CAIXA-01", text);
        Assert.Contains("Resolvido pela automação", text);
        Assert.DoesNotContain("EVIL", text);                 // o filtro de destino vale na exportação
        Assert.DoesNotContain("99999", text);                // comentário do usuário nunca sai
        Assert.Equal(3, text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);   // cabeçalho + 2 linhas
    }

    [Fact]
    public async Task Exportar_nao_deixa_nome_de_maquina_virar_formula()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(FlowResult.NotResolved, machine: "=HYPERLINK(\"x\")"));

        using var http = painel.CreateClient();
        var text = await (await http.GetAsync("/api/chamados/exportar")).Content.ReadAsStringAsync();

        Assert.Contains("'=HYPERLINK", text);
        Assert.DoesNotContain(";=HYPERLINK", text);
    }
}
