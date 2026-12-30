namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// Código de barras Code 128 (conjunto B: letras, números e sinais comuns), feito aqui para não depender de pacote. Devolve os
/// módulos (true = barra preta) já com a zona de silêncio; quem desenha só multiplica pela largura de um módulo. Regra pura.
/// </summary>
public static class Code128
{
    /// <summary>Largura das barras e espaços de cada símbolo (barra, espaço, barra...), em módulos; o índice é o valor do símbolo.</summary>
    internal static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232"
    ];

    internal const int StartB = 104;
    internal const string Stop = "2331112";

    /// <summary>Zona de silêncio de cada lado, em módulos (a norma pede pelo menos 10).</summary>
    public const int QuietZone = 10;

    /// <summary>Só o que o conjunto B escreve: do espaço ao til (ASCII 32 a 126).</summary>
    public static bool CanEncode(string text) => text.Length > 0 && text.All(c => c is >= ' ' and <= '~');

    /// <summary>Os valores dos símbolos: início B, os caracteres, o dígito verificador (soma ponderada módulo 103).</summary>
    public static IReadOnlyList<int> Symbols(string text)
    {
        if (!CanEncode(text)) throw new ArgumentException("o Code 128 B só escreve caracteres de 32 a 126.", nameof(text));
        var values = new List<int> { StartB };
        values.AddRange(text.Select(c => c - 32));
        var check = StartB;
        for (var i = 1; i < values.Count; i++) check += i * values[i];
        values.Add(check % 103);
        return values;
    }

    /// <summary>Os módulos de um lado a outro, com a zona de silêncio; true = barra.</summary>
    public static bool[] Modules(string text)
    {
        var modules = new List<bool>();
        modules.AddRange(Enumerable.Repeat(false, QuietZone));
        foreach (var pattern in Symbols(text).Select(v => Patterns[v]).Append(Stop))
            for (var i = 0; i < pattern.Length; i++)
                modules.AddRange(Enumerable.Repeat(i % 2 == 0, pattern[i] - '0'));
        modules.AddRange(Enumerable.Repeat(false, QuietZone));
        return [.. modules];
    }
}
