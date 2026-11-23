using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Catalog;
using AutomationPlatform.Server.Api.Data;
using AutomationPlatform.Server.Api.Tickets;
using Microsoft.Extensions.DependencyInjection;

namespace AutomationPlatform.Server.Tests;

public class CatalogTests
{
    private static readonly PrinterCatalog Real = PrinterCatalog.Load(PrinterCatalog.DefaultPath);

    [Fact]
    public void O_catalogo_tem_os_36_modelos_homologados_nas_tres_categorias()
    {
        Assert.Equal(36, Real.Models.Count);
        Assert.Equal(7, Real.Models.Count(m => m.Category == PrinterCategory.Fiscal));
        Assert.Equal(19, Real.Models.Count(m => m.Category == PrinterCategory.Thermal));
        Assert.Equal(10, Real.Models.Count(m => m.Category == PrinterCategory.Label));
        Assert.All(Real.Models.Where(m => m.Category == PrinterCategory.Fiscal), m => Assert.True(m.OnlySantaCatarina));
    }

    [Theory]
    [InlineData("MP-4200 TH FI", "Bematech 4200 TH FI", PrinterCategory.Fiscal)]
    [InlineData("MP-4200 TH", "Bematech 4200 TH", PrinterCategory.Thermal)]
    [InlineData("EPSON TM-T20X Receipt", "Epson TM-T20X", PrinterCategory.Thermal)]
    [InlineData("EPSON TM-T20II Receipt5", "Epson TM-T20", PrinterCategory.Thermal)]
    [InlineData("EPSON TM-T900F", "Epson TM-T900F", PrinterCategory.Fiscal)]
    [InlineData("Control iD PrintiD Touch", "Control iD Print iD Touch", PrinterCategory.Thermal)]
    [InlineData("Control iD PrintiD", "Control iD Print iD", PrinterCategory.Thermal)]
    [InlineData("ZDesigner ZD220-203dpi ZPL", "Zebra ZD220", PrinterCategory.Label)]
    [InlineData("ELGIN i9(USB)", "Elgin i9", PrinterCategory.Thermal)]
    [InlineData("Argox OS-214 plus PPLA", "Argox OS 214 plus", PrinterCategory.Label)]
    public void Reconhece_o_modelo_pelo_driver_e_o_trecho_mais_longo_vence(string driver, string expected, PrinterCategory category)
    {
        var c = Real.Classify("Fila qualquer", driver, "1.0.0.0");

        Assert.Equal(expected, c.Model?.DisplayName);
        Assert.Equal(category, c.Model!.Category);
    }

    [Fact]
    public void Driver_e_fila_sao_lidos_separados_para_a_emenda_nao_criar_modelo_falso()
    {
        // Juntos, "MP-4200 TH" + "Fiscal da loja" formariam "...THFI", o trecho do modelo fiscal.
        var c = Real.Classify("Fiscal da loja", "MP-4200 TH", "1.0.0.0");

        Assert.Equal("Bematech 4200 TH", c.Model?.DisplayName);
    }

    [Fact]
    public void Driver_fora_do_catalogo_e_nao_catalogado_e_sem_driver_lido_nao_inventa()
    {
        Assert.Equal(new Classification(null, DriverStatus.NotCatalogued), Real.Classify("HP LaserJet", "HP Universal Printing PCL 6", "61.0.0.0"));
        Assert.Equal(Classification.None, Real.Classify(null, null, null));
        Assert.Equal(DriverStatus.NotRead, Real.Classify("Impressora qualquer", null, null).DriverStatus);
    }

    [Fact]
    public void Fila_com_nome_do_modelo_e_reconhecida_mesmo_sem_driver_mas_a_situacao_do_driver_fica_nao_lida()
    {
        var c = Real.Classify("Elgin i9 do caixa", null, null);

        Assert.Equal("Elgin i9", c.Model?.DisplayName);
        Assert.Equal(DriverStatus.NotRead, c.DriverStatus);
    }

    [Fact]
    public void Sem_versao_homologada_no_catalogo_nunca_diz_que_esta_atualizado()
    {
        Assert.Equal(DriverStatus.ApprovedVersionUnknown, Real.Classify("x", "ELGIN i9(USB)", "9.9.9.9").DriverStatus);
    }

    [Theory]
    [InlineData("2.0.0.0", DriverStatus.Matches)]
    [InlineData("1.9.3.0", DriverStatus.Older)]
    [InlineData("2.1.0.0", DriverStatus.Newer)]
    [InlineData("v2-beta", DriverStatus.Different)]
    public void Compara_a_versao_instalada_com_a_homologada(string installed, DriverStatus expected)
    {
        var catalog = Catalog(new CatalogModel("Elgin", "i9", PrinterCategory.Thermal, false, "2.0.0.0"), "Elgin i9");

        Assert.Equal(expected, catalog.Classify("Caixa", "ELGIN i9(USB)", installed).DriverStatus);
    }

    private static PrinterCatalog Catalog(CatalogModel model, params string[] patterns) =>
        new([model], new Dictionary<CatalogModel, string[]> { [model] = patterns });

    [Fact]
    public async Task Chamado_chega_com_modelo_categoria_e_driver_e_a_lista_filtra_por_categoria()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(WithDriver(Reports.Make(printer: "Caixa 1"), "Caixa 1", "MP-4200 TH FI", "4.1.0.0"));
        await painel.SendOkAsync(WithDriver(Reports.Make(printer: "Etiquetas"), "Etiquetas", "ZDesigner ZD220-203dpi ZPL", "5.1.7.0"));
        await painel.SendOkAsync(Reports.Make(printer: "Sem driver"));

        var fiscal = Assert.Single((await painel.GetAsync<TicketPage>("/api/chamados?categoria=Fiscal")).Items);
        Assert.Equal(("Bematech", "4200 TH FI", true), (fiscal.PrinterBrand, fiscal.PrinterModel, fiscal.OnlySantaCatarina));
        Assert.Equal(("MP-4200 TH FI", "4.1.0.0", "Bematech"), (fiscal.DriverName, fiscal.DriverVersion, fiscal.DriverManufacturer));
        Assert.Equal(DriverStatus.ApprovedVersionUnknown, fiscal.DriverStatus);

        Assert.Single((await painel.GetAsync<TicketPage>("/api/chamados?categoria=Label")).Items);
        var unread = (await painel.GetAsync<TicketPage>("/api/chamados?busca=Sem driver")).Items.Single();
        Assert.Equal(DriverStatus.NotRead, unread.DriverStatus);
        Assert.Null(unread.PrinterCategory);
    }

    [Fact]
    public async Task Catalogo_melhorado_reclassifica_os_chamados_antigos()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(WithDriver(Reports.Make(printer: "Caixa"), "Caixa", "ELGIN i9(USB)", "1.9.0.0"));
        Assert.Equal(DriverStatus.ApprovedVersionUnknown, painel.Db(db => db.Tickets.Single()).DriverStatus);

        // O suporte informa a versão homologada da Elgin i9.
        var improved = Catalog(new CatalogModel("Elgin", "i9", PrinterCategory.Thermal, false, "2.0.0.0"), "Elgin i9");
        using (var scope = painel.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await CatalogClassifier.ReclassifyAllAsync(db, improved));
            Assert.Equal(0, await CatalogClassifier.ReclassifyAllAsync(db, improved));   // nada mudou na segunda vez
        }

        var ticket = painel.Db(db => db.Tickets.Single());
        Assert.Equal(DriverStatus.Older, ticket.DriverStatus);
        Assert.Equal("2.0.0.0", ticket.ApprovedDriverVersion);
    }

    [Fact]
    public async Task Catalogo_e_publicado_para_o_painel()
    {
        using var painel = new PainelFactory();

        var models = await painel.GetAsync<List<CatalogModelDto>>("/api/catalogo");

        Assert.Equal(36, models.Count);
    }

    private static DiagnosticReport WithDriver(DiagnosticReport report, string printer, string driver, string version) =>
        report with
        {
            Timeline = [.. report.Timeline, new TimelineEntry(report.CompletedAtUtc, TimelineKind.DriverFound, $"{printer}: driver '{driver}'.",
                Reports.Data(("printer", printer), ("driver", driver), ("version", version), ("manufacturer", driver.StartsWith("MP") ? "Bematech" : "Zebra")))]
        };
}
