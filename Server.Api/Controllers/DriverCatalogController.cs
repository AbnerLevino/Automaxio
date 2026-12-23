using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Server.Api.Catalog;
using Microsoft.AspNetCore.Mvc;

namespace AutomationPlatform.Server.Api.Controllers;

/// <summary>
/// O catálogo de pacotes de driver (o mesmo <c>drivers.json</c> embutido que a janela e o executor elevado usam). Só leitura:
/// o servidor mostra o que existe, não distribui o pacote. Hoje só a Argox OS-214 plus está cadastrada.
/// </summary>
[ApiController]
[Route("api/catalogo/drivers")]
public sealed class DriverCatalogController(IDriverPackageSource drivers) : ControllerBase
{
    /// <summary>Todos os modelos cadastrados, com ou sem pacote.</summary>
    [HttpGet]
    public IEnumerable<DriverModelDto> List() => drivers.Models.Select(DriverModelDto.From);

    /// <summary>Se há pacote de driver para o modelo e onde ele está. 404 = modelo não cadastrado.</summary>
    [HttpGet("{modeloId}")]
    [ProducesResponseType<DriverModelDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<DriverModelDto> Get(string modeloId) =>
        drivers.Find(modeloId) is { } model ? DriverModelDto.From(model) : NotFound();
}
