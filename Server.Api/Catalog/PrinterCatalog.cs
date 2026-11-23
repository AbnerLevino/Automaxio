using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutomationPlatform.Server.Api.Catalog;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PrinterCategory
{
    Fiscal,
    Thermal,
    Label
}

/// <summary>Como o driver instalado se compara com o homologado. Nunca diz "atualizado" sem saber a versão homologada.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DriverStatus
{
    /// <summary>A automação não registrou o driver (relatório antigo, ou a leitura falhou).</summary>
    NotRead,
    /// <summary>O modelo não está entre os homologados.</summary>
    NotCatalogued,
    /// <summary>Modelo homologado, mas o catálogo ainda não tem a versão aprovada.</summary>
    ApprovedVersionUnknown,
    Matches,
    Older,
    Newer,
    /// <summary>Versões diferentes que não dá para comparar como números.</summary>
    Different
}

/// <summary>Um modelo homologado.</summary>
public sealed record CatalogModel(string Brand, string Model, PrinterCategory Category, bool OnlySantaCatarina, string? ApprovedVersion)
{
    public string DisplayName => $"{Brand} {Model}";
}

/// <summary>O que o catálogo concluiu sobre a impressora de um chamado.</summary>
public sealed record Classification(CatalogModel? Model, DriverStatus DriverStatus)
{
    public static Classification None { get; } = new(null, DriverStatus.NotRead);
}

/// <summary>
/// O catálogo das impressoras homologadas (Catalog/printers.json). Reconhece o modelo pelo nome do driver e da fila
/// e compara a versão do driver com a homologada. Fica no servidor de propósito: melhorar o catálogo não exige
/// reinstalar nada nas máquinas dos clientes, e os chamados antigos são reclassificados.
/// </summary>
public sealed class PrinterCatalog
{
    private readonly List<(string Pattern, CatalogModel Model)> _patterns;

    public PrinterCatalog(IEnumerable<CatalogModel> models, IReadOnlyDictionary<CatalogModel, string[]> patterns)
    {
        Models = models.ToList();
        // Mais longo primeiro: "4200 TH FI" precisa ganhar de "4200 TH".
        _patterns = patterns
            .SelectMany(p => p.Value.Select(text => (Pattern: Normalize(text), Model: p.Key)))
            .Where(p => p.Pattern.Length > 0)
            .OrderByDescending(p => p.Pattern.Length)
            .ToList();
    }

    public IReadOnlyList<CatalogModel> Models { get; }

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Catalog", "printers.json");

    /// <summary>
    /// Reconhece o modelo e compara o driver. Procura primeiro no nome do driver (a evidência mais forte) e só
    /// depois no nome da fila, cada um separado: juntar os dois criaria falsos encontros na emenda
    /// ("MP-4200 TH" + "Fila" viraria "...THFI", o modelo fiscal).
    /// </summary>
    public Classification Classify(string? printerName, string? driverName, string? driverVersion)
    {
        if (string.IsNullOrWhiteSpace(printerName) && string.IsNullOrWhiteSpace(driverName)) return Classification.None;

        var model = Match(driverName) ?? Match(printerName);
        if (model is null) return new(null, driverName is null ? DriverStatus.NotRead : DriverStatus.NotCatalogued);
        return new(model, Compare(driverName, driverVersion, model.ApprovedVersion));
    }

    private CatalogModel? Match(string? name)
    {
        if (name is null) return null;
        var text = Normalize(name);
        return text.Length == 0 ? null : _patterns.FirstOrDefault(p => text.Contains(p.Pattern, StringComparison.Ordinal)).Model;
    }

    private static DriverStatus Compare(string? driverName, string? installed, string? approved)
    {
        if (driverName is null || installed is null) return DriverStatus.NotRead;
        if (approved is null) return DriverStatus.ApprovedVersionUnknown;
        if (Version.TryParse(installed, out var a) && Version.TryParse(approved, out var b))
            return a == b ? DriverStatus.Matches : a < b ? DriverStatus.Older : DriverStatus.Newer;
        return string.Equals(installed.Trim(), approved.Trim(), StringComparison.OrdinalIgnoreCase) ? DriverStatus.Matches : DriverStatus.Different;
    }

    /// <summary>Maiúsculas, só letras e números: "MP-4200 TH" e "mp4200th" são a mesma coisa.</summary>
    public static string Normalize(string text) =>
        new(text.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    // ---------- leitura do arquivo ----------

    private sealed record FileShape(List<FileModel>? Modelos);

    private sealed record FileModel(
        string Marca, string Modelo, string Categoria, bool? SomenteSC, List<string>? Reconhecer, string? VersaoHomologada);

    public static PrinterCatalog Load(string path)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true
        };
        var file = JsonSerializer.Deserialize<FileShape>(File.ReadAllText(path), options)
                   ?? throw new InvalidDataException($"Catálogo vazio: {path}");

        var patterns = new Dictionary<CatalogModel, string[]>();
        foreach (var m in file.Modelos ?? [])
        {
            var category = m.Categoria.Trim().ToLowerInvariant() switch
            {
                "fiscal" => PrinterCategory.Fiscal,
                "termica" or "térmica" => PrinterCategory.Thermal,
                "etiqueta" => PrinterCategory.Label,
                _ => throw new InvalidDataException($"Categoria desconhecida no catálogo: '{m.Categoria}' ({m.Marca} {m.Modelo}).")
            };
            var model = new CatalogModel(m.Marca.Trim(), m.Modelo.Trim(), category, m.SomenteSC == true,
                string.IsNullOrWhiteSpace(m.VersaoHomologada) ? null : m.VersaoHomologada.Trim());
            patterns[model] = (m.Reconhecer ?? []).ToArray();
        }
        return new PrinterCatalog(patterns.Keys, patterns);
    }
}
