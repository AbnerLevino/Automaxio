using System.Globalization;

namespace AutomationPlatform.Contracts;

/// <summary>
/// Uma tentativa de conectar a uma impressora compartilhada. É o dado que o "cérebro" estuda depois: o que deu errado
/// (<see cref="ErrorCode"/>), o que foi feito em seguida (<see cref="Applied"/>) e se funcionou.
/// </summary>
/// <param name="Number">1 = a primeira tentativa, antes de qualquer correção.</param>
/// <param name="Phase"><see cref="SharingTimeline.Initial"/>, <see cref="SharingTimeline.Targeted"/> (comando do erro) ou <see cref="SharingTimeline.Package"/> (pacote completo).</param>
/// <param name="ErrorCode">O código numérico que o Windows devolveu (nunca o texto, que muda com o idioma); null quando conectou.</param>
/// <param name="Applied">Os passos aplicados imediatamente antes desta tentativa, na ordem.</param>
/// <param name="TableVersion">A versão da tabela de conhecimento que decidiu os passos: permite comparar versões depois.</param>
public sealed record ConnectAttempt(
    int Number, string Phase, int? ErrorCode, IReadOnlyList<string> Applied, bool Connected, int TableVersion)
{
    /// <summary>Os grupos aplicados antes desta tentativa.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];
    /// <summary>Houve reinício de serviço antes desta tentativa.</summary>
    public bool Restarted { get; init; }
    /// <summary>Em que contexto a tentativa aconteceu (modo, edições, builds, sondagem). Nunca IP nem senha.</summary>
    public IReadOnlyDictionary<string, string>? Context { get; init; }
}

/// <summary>
/// Como as tentativas de conexão vão na linha do tempo do relatório. Usa <see cref="TimelineKind.TechnicalNote"/> com
/// <see cref="TimelineEntry.Data"/> estruturado: um tipo de evento novo faria um servidor antigo recusar o relatório, e a
/// análise da Jornada ignora observações técnicas (as tentativas não mudam "onde o atendimento parou").
/// Este arquivo é o contrato entre quem grava (a janela) e quem lê (o painel).
/// </summary>
public static class SharingTimeline
{
    public const string AttemptType = "connect-attempt";
    public const string Initial = "initial";
    public const string Targeted = "targeted";
    public const string Package = "package";
    /// <summary>Tentar de novo sem mudar nada no cliente (depois de arrumar o servidor).</summary>
    public const string Retry = "retry";

    private const char Separator = '|';   // o mesmo separador de listas do GuidedTimeline

    /// <summary>O código como o Windows costuma mostrar: <c>0x0000011B</c>.</summary>
    public static string FormatError(int code) => $"0x{unchecked((uint)code):X8}";

    /// <summary>Lê "0x11B" ou "0x0000011B". Texto que não é hexadecimal vira null.</summary>
    public static int? ParseError(string? text)
    {
        if (text is null) return null;
        var hex = text.Trim();
        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex[2..];
        return uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
            ? unchecked((int)value)
            : null;
    }

    public static TimelineEntry ToEntry(DateTimeOffset at, ConnectAttempt attempt)
    {
        var data = new Dictionary<string, string>
        {
            ["type"] = AttemptType,
            ["attempt"] = attempt.Number.ToString(CultureInfo.InvariantCulture),
            ["phase"] = attempt.Phase,
            ["result"] = attempt.Connected ? "connected" : "failed",
            ["table"] = attempt.TableVersion.ToString(CultureInfo.InvariantCulture)
        };
        if (attempt.ErrorCode is { } code) data["error"] = FormatError(code);
        if (attempt.Applied.Count > 0) data["applied"] = string.Join(Separator, attempt.Applied);
        if (attempt.Groups.Count > 0) data["groups"] = string.Join(Separator, attempt.Groups);
        if (attempt.Restarted) data["restart"] = "true";
        foreach (var (key, value) in attempt.Context ?? new Dictionary<string, string>()) data.TryAdd(key, value);

        var what = attempt.Connected ? "conectou" : attempt.ErrorCode is { } e ? $"erro {FormatError(e)}" : "falhou sem código";
        var after = attempt.Applied.Count > 0 ? $", depois de aplicar {attempt.Applied.Count} passo(s)" : "";
        return new TimelineEntry(at, TimelineKind.TechnicalNote, $"Tentativa {attempt.Number} ({PhaseText(attempt.Phase)}): {what}{after}.", data);
    }

    /// <summary>A tentativa que uma entrada da linha do tempo registra, ou null se a entrada é de outro assunto ou está mal formada.</summary>
    public static ConnectAttempt? TryParse(TimelineEntry entry)
    {
        if (entry.Kind != TimelineKind.TechnicalNote || entry.Data is not { } data) return null;
        if (!data.TryGetValue("type", out var type) || type != AttemptType) return null;
        if (!data.TryGetValue("attempt", out var number) || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return null;
        if (!data.TryGetValue("phase", out var phase) || !data.TryGetValue("result", out var result)) return null;
        if (!data.TryGetValue("table", out var table) || !int.TryParse(table, NumberStyles.None, CultureInfo.InvariantCulture, out var version)) return null;

        int? error = data.TryGetValue("error", out var errorText) ? ParseError(errorText) : null;
        var applied = data.TryGetValue("applied", out var list)
            ? list.Split(Separator, StringSplitOptions.RemoveEmptyEntries)
            : [];
        var groups = data.TryGetValue("groups", out var ids) ? ids.Split(Separator, StringSplitOptions.RemoveEmptyEntries) : [];
        return new ConnectAttempt(n, phase, error, applied, result == "connected", version)
            { Groups = groups, Restarted = data.GetValueOrDefault("restart") == "true" };
    }

    private static string PhaseText(string phase) => phase switch
    {
        Initial => "primeira",
        Targeted => "comando do erro",
        Package => "pacote completo",
        Retry => "de novo",
        _ => phase
    };
}
