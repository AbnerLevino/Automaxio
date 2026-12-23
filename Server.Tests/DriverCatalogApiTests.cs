using System.Net;
using AutomationPlatform.Server.Api.Catalog;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Tests;

public class DriverCatalogApiTests
{
    [Fact]
    public async Task Argox_tem_pacote_e_a_rota_diz_onde_ele_esta()
    {
        using var painel = new PainelFactory();

        var model = await painel.GetAsync<DriverModelDto>("/api/catalogo/drivers/argox-os-214-plus");

        Assert.True(model.PackageAvailable);
        Assert.Equal("Argox", model.Manufacturer);
        Assert.Equal(@"drivers\argox-os-214-plus\argox.inf", model.Package!.Location);
        Assert.Equal("Seagull Software, LLC", model.Package.Signer);
        Assert.Equal("2024.3.0.0", model.Package.Version);
    }

    [Fact]
    public async Task Modelo_nao_cadastrado_e_404()
    {
        using var painel = new PainelFactory();

        var response = await painel.CreateClient().GetAsync("/api/catalogo/drivers/zebra-gc420t");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_lista_tem_so_a_argox_por_enquanto()
    {
        using var painel = new PainelFactory();

        var models = await painel.GetAsync<List<DriverModelDto>>("/api/catalogo/drivers");

        Assert.Equal("argox-os-214-plus", Assert.Single(models).ModelId);
    }

    [Fact]
    public async Task A_rota_antiga_do_catalogo_homologado_continua_igual()
    {
        using var painel = new PainelFactory();

        var models = await painel.GetAsync<List<CatalogModelDto>>("/api/catalogo");

        Assert.Equal(36, models.Count);
    }
}
