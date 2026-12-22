using System.Text;
using System.Text.Json;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>
/// O que o computador da impressora "diz" ao outro, num texto que o técnico copia e cola. NUNCA leva a senha. Vem de fora, então
/// cada campo é validado antes de ser usado.
/// </summary>
public sealed record ConnectionCode(
    string Computer, IReadOnlyList<string> Addresses, string Share, ServerMode Mode, int Build, string Edition,
    IReadOnlyList<string> Applied, DateTimeOffset PreparedAtUtc)
{
    private const string Prefix = "AMX1:";
    private const int MaxLength = 4000;

    private sealed record Raw(string? C, List<string>? A, string? S, string? M, int B, string? E, List<string>? P, DateTimeOffset T);

    public static bool LooksLikeCode(string? text) => text?.TrimStart().StartsWith("AMX", StringComparison.OrdinalIgnoreCase) == true;

    public string Encode()
    {
        var raw = new Raw(Computer, [.. Addresses], Share, ServerModes.Id(Mode), Build, Edition, [.. Applied], PreparedAtUtc);
        return Prefix + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(raw));
    }

    /// <summary>null = não é um código desta versão, ou algum campo não passou na validação.</summary>
    public static ConnectionCode? TryDecode(string? text, KnowledgeTable table)
    {
        var value = text?.Trim();
        if (value is null || value.Length > MaxLength || !value.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        Raw? raw;
        try { raw = JsonSerializer.Deserialize<Raw>(Encoding.UTF8.GetString(Convert.FromBase64String(value[Prefix.Length..]))); }
        catch (Exception ex) when (ex is FormatException or JsonException) { return null; }

        if (raw is not { C: { } computer, A: { } addresses, S: { } share, E: { } edition, P: { } applied }) return null;
        if (SharingAddress.Parse(computer) is not { IsIp: false, Share: null } target || target.Server != computer) return null;
        if (addresses.Count > 8 || addresses.Any(a => SharingAddress.Parse(a) is not { IsIp: true, Share: null })) return null;
        if (!SharingAddress.TryShareName(share, out var name) || name != share) return null;
        var mode = ServerModes.Parse(raw.M);
        if (mode == ServerMode.Unknown || raw.B is < 0 or > 1_000_000) return null;
        if (edition.Length > 60 || !edition.All(char.IsLetterOrDigit)) return null;
        if (applied.Count > 30 || applied.Any(id => id is null || !table.Steps.ContainsKey(id))) return null;

        return new ConnectionCode(computer, addresses, share, mode, raw.B, edition, applied, raw.T);
    }
}
