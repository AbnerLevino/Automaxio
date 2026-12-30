using System.Globalization;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// O símbolo do autor (Arktall, de Abner Levino), copiado de <c>03_simbolo_azul.svg</c>: uma caixa em traço grosso, o "alto-falante"
/// e a barra de baixo, numa grade de 256 × 256. É o mesmo desenho na janela (WPF lê os caminhos direto) e na etiqueta de teste
/// (que usa <see cref="Parse"/>). Só formas chapadas: na térmica o azul vira preto sólido e sai nítido.
/// </summary>
public static class AuthorMark
{
    public const double Grid = 256;

    /// <summary>A caixa: um traço (sem preenchimento) com pontas e cantos arredondados.</summary>
    public const string Outline = "M52 78 L128 40 L204 73 L204 174 L158 203";
    public const double OutlineWidth = 22;

    public const string Speaker = "M48 111 H78 L145 85 Q154 82 154 92 V157 Q154 166 145 163 L78 138 H48 Q40 138 40 130 V119 Q40 111 48 111 Z";
    public const string LowerBar = "M51 160 L99 168 Q107 169 107 177 Q107 185 98 185 H51 Q40 185 40 174 V171 Q40 158 51 160 Z";

    /// <summary>A cor do SVG (na tela); na etiqueta é preto.</summary>
    public const string Blue = "#087BFF";

    /// <summary>A assinatura escrita que acompanha o símbolo.</summary>
    public const string Signature = "criado por Abner Levino · Arktall";

    public enum Kind { Move, Line, Quad, Close }

    /// <param name="Control">Só na curva (Q): o ponto de controle.</param>
    public sealed record Segment(Kind Kind, (double X, double Y) To, (double X, double Y)? Control = null);

    /// <summary>Lê os comandos absolutos que o símbolo usa (M, L, H, V, Q, Z); qualquer outro é recusado, nada é adivinhado.</summary>
    public static IReadOnlyList<Segment> Parse(string data)
    {
        var tokens = Tokenize(data);
        var segments = new List<Segment>();
        (double X, double Y) at = (0, 0);
        var i = 0;
        double Next() => double.Parse(tokens[i++], CultureInfo.InvariantCulture);
        while (i < tokens.Count)
        {
            var command = tokens[i++];
            switch (command)
            {
                case "M": at = (Next(), Next()); segments.Add(new(Kind.Move, at)); break;
                case "L": at = (Next(), Next()); segments.Add(new(Kind.Line, at)); break;
                case "H": at = (Next(), at.Y); segments.Add(new(Kind.Line, at)); break;
                case "V": at = (at.X, Next()); segments.Add(new(Kind.Line, at)); break;
                case "Q":
                    var control = (Next(), Next());
                    at = (Next(), Next());
                    segments.Add(new(Kind.Quad, at, control));
                    break;
                case "Z": segments.Add(new(Kind.Close, at)); break;
                default: throw new FormatException($"comando de caminho não aceito: '{command}'.");
            }
        }
        return segments;
    }

    private static List<string> Tokenize(string data)
    {
        var tokens = new List<string>();
        var number = new System.Text.StringBuilder();
        void Flush() { if (number.Length > 0) { tokens.Add(number.ToString()); number.Clear(); } }
        foreach (var c in data)
        {
            if (char.IsLetter(c)) { Flush(); tokens.Add(c.ToString()); }
            else if (c is ' ' or ',') Flush();
            else number.Append(c);
        }
        Flush();
        return tokens;
    }
}
