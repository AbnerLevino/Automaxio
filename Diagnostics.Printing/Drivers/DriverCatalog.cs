using System.Text.Json;
using System.Text.RegularExpressions;
using AutomationPlatform.Diagnostics.Printing.Identification;

namespace AutomationPlatform.Diagnostics.Printing.Drivers;

/// <summary>
/// O pacote de driver de um modelo, como ele fica na pasta do Automaxion: <c>drivers\{Folder}\{Inf}</c>.
/// O caminho é sempre relativo e montado por quem instala (o executor elevado), nunca recebido de fora.
/// </summary>
/// <param name="ActionId">A ação que instala este pacote (<see cref="PrinterActionIds"/>). Uma por modelo.</param>
/// <param name="Folder">Nome da pasta do pacote dentro de <c>drivers\</c>. Só um nome, sem barras.</param>
/// <param name="Inf">O arquivo .inf que o pnputil recebe.</param>
/// <param name="Catalog">O arquivo .cat assinado que o .inf declara (<c>CatalogFile=</c>).</param>
/// <param name="Signer">O nome (CN) exato de quem assina o .cat. Outro signatário = não instala.</param>
/// <param name="QueueDriver">O nome do driver que a fila criada deve mostrar; é o que a verificação posterior procura.</param>
/// <param name="Evidence">De onde vieram estes dados. Nunca inventado.</param>
public sealed record DriverPackage(
    string ActionId, string Folder, string Inf, string Catalog, string Signer,
    string Provider, string Version, string QueueDriver, string Evidence)
{
    /// <summary>"argox-os-214-plus\argox.inf": onde o .inf fica, relativo à pasta <c>drivers\</c>.</summary>
    public string RelativeInfPath => Path.Combine(Folder, Inf);

    /// <summary>"argox-os-214-plus\Argox.cat": onde o .cat fica, relativo à pasta <c>drivers\</c>.</summary>
    public string RelativeCatalogPath => Path.Combine(Folder, Catalog);
}

/// <summary>Um modelo cadastrado: como reconhecê-lo e, se houver, o pacote que o instala.</summary>
/// <param name="Id">Identificador estável do modelo (ex.: "argox-os-214-plus"); é o <c>{modeloId}</c> da rota do servidor.</param>
/// <param name="Ieee1284Prefixes">Começos do texto IEEE 1284 que identificam o modelo (comparados só por letras e números).</param>
/// <param name="Package">null = o modelo é conhecido, mas ainda não há pacote preparado.</param>
public sealed record DriverModel(
    string Id, string Manufacturer, string Model, IReadOnlyList<string> Ieee1284Prefixes, string Evidence, DriverPackage? Package)
{
    public string DisplayName => $"{Manufacturer} {Model}";

    /// <summary>
    /// true = o que a identificação USB achou é este modelo: pelo <paramref name="catalogId"/> (tabela VID/PID) ou pelo
    /// começo do texto IEEE 1284. O texto pode vir cortado em 20 caracteres pelo Windows, por isso o prefixo cadastrado
    /// deve caber nesse limite.
    /// </summary>
    public bool Matches(string? modelText, string? catalogId)
    {
        if (catalogId is not null && string.Equals(catalogId, Id, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrWhiteSpace(modelText)) return false;
        var text = DriverCatalog.Normalize(modelText);
        return Ieee1284Prefixes.Any(p => text.StartsWith(DriverCatalog.Normalize(p), StringComparison.Ordinal));
    }
}

/// <summary>
/// De onde vem a informação "há pacote de driver para este modelo, e onde ele está". A versão real é o
/// <see cref="DriverCatalog"/> embutido; os testes podem usar outra.
/// </summary>
public interface IDriverPackageSource
{
    IReadOnlyList<DriverModel> Models { get; }

    /// <summary>O modelo pelo id; null = não cadastrado.</summary>
    DriverModel? Find(string modelId);

    /// <summary>O modelo cuja ação de instalação tem este id; null = nenhum pacote usa essa ação.</summary>
    DriverModel? FindByAction(string actionId);

    /// <summary>O modelo cadastrado que bate com um equipamento identificado; null = não identificado ou não cadastrado.</summary>
    DriverModel? Match(string? modelText, string? catalogId);
}

/// <summary>
/// O catálogo de pacotes de driver (<c>drivers.json</c>, embutido no programa, no mesmo padrão da tabela VID/PID e do
/// catálogo do compartilhamento). Uma fonte só para a janela, o executor elevado e o servidor: o executor decide o que
/// instalar pelo que está DENTRO do próprio programa, nunca por algo vindo da rede ou da linha de comando.
/// <see cref="Parse"/> valida tudo: um nome de pasta com barra, um .inf sem extensão ou uma ação repetida falham ao
/// carregar, não no meio de um atendimento.
/// </summary>
public sealed class DriverCatalog : IDriverPackageSource
{
    private static readonly Regex ModelId = new("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private DriverCatalog(int version, IReadOnlyList<DriverModel> models)
    {
        Version = version;
        Models = models;
    }

    public int Version { get; }
    public IReadOnlyList<DriverModel> Models { get; }

    /// <summary>O catálogo que vem embutido no programa.</summary>
    public static DriverCatalog Default => DefaultCatalog.Value;
    private static readonly Lazy<DriverCatalog> DefaultCatalog = new(LoadEmbedded);

    public DriverModel? Find(string modelId) =>
        Models.FirstOrDefault(m => string.Equals(m.Id, modelId?.Trim(), StringComparison.OrdinalIgnoreCase));

    public DriverModel? FindByAction(string actionId) =>
        Models.FirstOrDefault(m => m.Package is { } p && string.Equals(p.ActionId, actionId, StringComparison.Ordinal));

    public DriverModel? Match(string? modelText, string? catalogId) =>
        Models.FirstOrDefault(m => m.Matches(modelText, catalogId));

    /// <summary>Maiúsculas, só letras e números: "ARGOX OS-214 plus" e "argox_os214PLUS" são a mesma coisa.</summary>
    public static string Normalize(string text) =>
        new(text.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static DriverCatalog LoadEmbedded()
    {
        using var stream = typeof(DriverCatalog).Assembly.GetManifestResourceStream("drivers.json")
            ?? throw new InvalidDataException("O catálogo de drivers (drivers.json) não está embutido no programa.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    private sealed record RawPackage(
        string? ActionId, string? Folder, string? Inf, string? Catalog, string? Signer,
        string? Provider, string? Version, string? QueueDriver, string? Evidence);
    private sealed record RawModel(
        string? Id, string? Manufacturer, string? Model, List<string>? Ieee1284Prefixes, string? Evidence, RawPackage? Package);
    private sealed record Raw(int Version, List<RawModel>? Models);

    /// <summary>Lê e valida o JSON. Qualquer inconsistência vira <see cref="InvalidDataException"/> com a explicação.</summary>
    public static DriverCatalog Parse(string json)
    {
        Raw raw;
        try { raw = JsonSerializer.Deserialize<Raw>(json, Options) ?? throw new InvalidDataException("O catálogo está vazio."); }
        catch (JsonException ex) { throw new InvalidDataException($"O catálogo de drivers não é um JSON válido: {ex.Message}", ex); }

        if (raw.Version <= 0) throw new InvalidDataException("O catálogo de drivers precisa de uma versão maior que zero.");

        var models = new List<DriverModel>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var actions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in raw.Models ?? [])
        {
            var where = $"O modelo '{m.Id ?? "(sem id)"}'";
            if (m.Id is null || !ModelId.IsMatch(m.Id))
                throw new InvalidDataException($"{where} tem 'id' inválido: só letras minúsculas, dígitos e hífen (ex.: \"argox-os-214-plus\").");
            if (!ids.Add(m.Id)) throw new InvalidDataException($"{where} aparece duas vezes no catálogo.");
            foreach (var (field, value) in new[] { ("manufacturer", m.Manufacturer), ("model", m.Model), ("evidence", m.Evidence) })
                if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException($"{where} não tem '{field}'.");

            var prefixes = (m.Ieee1284Prefixes ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToList();
            if (prefixes.Any(p => Normalize(p).Length < 4))
                throw new InvalidDataException($"{where} tem um 'ieee1284Prefixes' curto demais: reconheceria modelos demais.");

            models.Add(new DriverModel(m.Id, m.Manufacturer!.Trim(), m.Model!.Trim(), prefixes, m.Evidence!.Trim(),
                m.Package is null ? null : ParsePackage(m.Package, where, actions)));
        }

        return new DriverCatalog(raw.Version, models);
    }

    private static DriverPackage ParsePackage(RawPackage p, string where, HashSet<string> actions)
    {
        foreach (var (field, value) in new[]
                 {
                     ("actionId", p.ActionId), ("folder", p.Folder), ("inf", p.Inf), ("catalog", p.Catalog), ("signer", p.Signer),
                     ("provider", p.Provider), ("version", p.Version), ("queueDriver", p.QueueDriver), ("evidence", p.Evidence)
                 })
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException($"{where}: o pacote não tem '{field}'.");

        if (!actions.Add(p.ActionId!)) throw new InvalidDataException($"{where}: a ação '{p.ActionId}' já é de outro pacote.");
        // A pasta e os arquivos viram caminho no executor elevado: só nomes simples, nada de "..\" ou "C:\".
        if (!IsPlainName(p.Folder!)) throw new InvalidDataException($"{where}: 'folder' precisa ser só um nome de pasta, sem barras nem '..'.");
        if (!IsPlainName(p.Inf!) || !p.Inf!.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{where}: 'inf' precisa ser só o nome de um arquivo .inf.");
        if (!IsPlainName(p.Catalog!) || !p.Catalog!.EndsWith(".cat", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{where}: 'catalog' precisa ser só o nome de um arquivo .cat.");

        return new DriverPackage(p.ActionId!.Trim(), p.Folder!.Trim(), p.Inf!.Trim(), p.Catalog!.Trim(), p.Signer!.Trim(),
            p.Provider!.Trim(), p.Version!.Trim(), p.QueueDriver!.Trim(), p.Evidence!.Trim());
    }

    private static bool IsPlainName(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length is > 0 and <= 128 && trimmed is not ("." or "..")
            && trimmed.IndexOfAny([.. Path.GetInvalidFileNameChars(), '/', '\\', ':']) < 0;
    }
}

/// <summary>Atalhos para perguntar ao catálogo sobre o que a identificação USB achou.</summary>
public static class DriverPackageSourceExtensions
{
    /// <summary>O modelo cadastrado para um equipamento sem fila; só quando ele foi identificado (nunca por palpite).</summary>
    public static DriverModel? Match(this IDriverPackageSource source, OrphanUsbDevice device) =>
        device.Identified ? source.Match(device.ModelText, device.CatalogId) : null;

    /// <summary>O modelo cadastrado para uma fila ligada a um USB identificado.</summary>
    public static DriverModel? Match(this IDriverPackageSource source, PrinterIdentification printer) =>
        printer is { Status: IdentificationStatus.Identified, Source: not IdentificationSource.QueueDriver }
            ? source.Match(printer.ModelText, printer.CatalogId)
            : null;
}
