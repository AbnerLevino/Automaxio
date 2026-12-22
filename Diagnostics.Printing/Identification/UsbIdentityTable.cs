using System.Text.Json;
using System.Text.RegularExpressions;

namespace AutomationPlatform.Diagnostics.Printing.Identification;

/// <summary>
/// Uma linha da tabela: um VID/PID de USB já visto numa máquina real, com o fabricante e o modelo que ele
/// identifica. Só serve de tradução para quando a impressora NÃO envia o texto IEEE 1284 (MFG/MDL) — quando
/// envia, o modelo vem dela mesma e esta tabela não é consultada.
/// </summary>
/// <param name="Vid">Vendor ID, 4 dígitos hexadecimais (ex.: "04B8").</param>
/// <param name="Pid">Product ID, 4 dígitos hexadecimais (ex.: "0202").</param>
/// <param name="Manufacturer">Nome do fabricante (ex.: "Epson").</param>
/// <param name="Model">Nome do modelo (ex.: "TM-T20").</param>
/// <param name="CatalogId">Id do modelo homologado (Server.Api/Catalog/printers.json), quando já existe correspondência.</param>
/// <param name="Evidence">De onde veio esta linha (ex.: "coletado em atendimento, 2026-12-22"). Nunca inventado.</param>
public sealed record UsbIdentityEntry(string Vid, string Pid, string Manufacturer, string Model, string? CatalogId, string Evidence);

/// <summary>
/// Tabela de tradução VID/PID → fabricante/modelo, para o segundo dos três caminhos de identificação de impressora
/// (1º: a própria impressora informa pelo texto IEEE 1284; 2º: esta tabela; 3º: o nome da fila, o menos confiável).
/// É DADO (<c>usb-ids.json</c>, embutido no programa), igual ao catálogo do compartilhamento: <see cref="Parse"/>
/// valida tudo, então um código mal formado falha ao carregar, não no meio de um atendimento.
/// A tabela começa vazia de propósito — cada linha só entra depois de ser vista numa máquina real.
/// </summary>
public sealed class UsbIdentityTable
{
    private static readonly Regex HexId = new("^[0-9A-Fa-f]{4}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private readonly IReadOnlyDictionary<(string Vid, string Pid), UsbIdentityEntry> _byId;

    private UsbIdentityTable(int version, IReadOnlyList<UsbIdentityEntry> devices)
    {
        Version = version;
        Devices = devices;
        _byId = devices.ToDictionary(d => (Key(d.Vid), Key(d.Pid)));
    }

    public int Version { get; }
    public IReadOnlyList<UsbIdentityEntry> Devices { get; }

    /// <summary>A tabela que vem embutida no programa.</summary>
    public static UsbIdentityTable Default => DefaultTable.Value;
    private static readonly Lazy<UsbIdentityTable> DefaultTable = new(LoadEmbedded);

    /// <summary>Procura pelo VID/PID (sem distinguir maiúsculas/minúsculas nem espaços nas pontas). Null = não está na tabela.</summary>
    public UsbIdentityEntry? Find(string vid, string pid) =>
        _byId.TryGetValue((Key(vid), Key(pid)), out var entry) ? entry : null;

    private static string Key(string hex) => hex.Trim().ToUpperInvariant();

    private static UsbIdentityTable LoadEmbedded()
    {
        using var stream = typeof(UsbIdentityTable).Assembly.GetManifestResourceStream("usb-ids.json")
            ?? throw new InvalidDataException("A tabela de identificação (usb-ids.json) não está embutida no programa.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    private sealed record RawDevice(string? Vid, string? Pid, string? Manufacturer, string? Model, string? CatalogId, string? Evidence);
    private sealed record Raw(int Version, List<RawDevice>? Devices);

    /// <summary>Lê e valida o JSON. Qualquer inconsistência vira <see cref="InvalidDataException"/> com a explicação.</summary>
    public static UsbIdentityTable Parse(string json)
    {
        Raw raw;
        try { raw = JsonSerializer.Deserialize<Raw>(json, Options) ?? throw new InvalidDataException("A tabela está vazia."); }
        catch (JsonException ex) { throw new InvalidDataException($"A tabela não é um JSON válido: {ex.Message}", ex); }

        if (raw.Version <= 0) throw new InvalidDataException("A tabela precisa de uma versão maior que zero.");

        var devices = new List<UsbIdentityEntry>();
        var seen = new HashSet<(string, string)>();
        foreach (var d in raw.Devices ?? [])
        {
            var where = $"O dispositivo {d.Vid ?? "(sem vid)"}/{d.Pid ?? "(sem pid)"}";
            if (!IsHexId(d.Vid)) throw new InvalidDataException($"{where} tem 'vid' inválido: precisa ser 4 dígitos hexadecimais (ex.: \"04B8\").");
            if (!IsHexId(d.Pid)) throw new InvalidDataException($"{where} tem 'pid' inválido: precisa ser 4 dígitos hexadecimais (ex.: \"0202\").");
            foreach (var (field, value) in new[] { ("manufacturer", d.Manufacturer), ("model", d.Model), ("evidence", d.Evidence) })
                if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException($"{where} não tem '{field}'.");

            var key = (Key(d.Vid!), Key(d.Pid!));
            if (!seen.Add(key)) throw new InvalidDataException($"{where} aparece duas vezes na tabela.");

            devices.Add(new UsbIdentityEntry(d.Vid!, d.Pid!, d.Manufacturer!, d.Model!, d.CatalogId, d.Evidence!));
        }

        return new UsbIdentityTable(raw.Version, devices);
    }

    private static bool IsHexId(string? value) => value is not null && HexId.IsMatch(value);
}
