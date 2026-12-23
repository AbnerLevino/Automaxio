using AutomationPlatform.Diagnostics.Printing.Drivers;

namespace AutomationPlatform.Server.Api.Catalog;

/// <summary>Um modelo do catálogo de drivers e, se houver, onde está o pacote que o instala.</summary>
/// <param name="ModelId">O id estável do modelo (o mesmo da rota).</param>
/// <param name="PackageAvailable">false = o modelo é conhecido, mas ainda não há pacote preparado.</param>
public sealed record DriverModelDto(
    string ModelId, string Manufacturer, string Model, string Evidence, bool PackageAvailable, DriverPackageDto? Package)
{
    public static DriverModelDto From(DriverModel m) => new(
        m.Id, m.Manufacturer, m.Model, m.Evidence, m.Package is not null,
        m.Package is { } p
            ? new DriverPackageDto($@"drivers\{p.Folder}\{p.Inf}", p.Inf, p.Catalog, p.Signer, p.Provider, p.Version, p.QueueDriver, p.Evidence)
            : null);
}

/// <summary>O pacote de driver de um modelo.</summary>
/// <param name="Location">Onde fica o .inf, relativo à pasta do Automaxion na máquina do cliente (ex.: <c>drivers\argox-os-214-plus\argox.inf</c>).</param>
/// <param name="Signer">Quem precisa ter assinado o .cat; outro signatário = o executor não instala.</param>
/// <param name="QueueDriver">O nome do driver que a fila criada deve mostrar depois da instalação.</param>
public sealed record DriverPackageDto(
    string Location, string Inf, string Catalog, string Signer, string Provider, string Version, string QueueDriver, string Evidence);
