using System.Globalization;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// O que vai na etiqueta (ou folha) de teste do Automaxion. Bonita, mas cada parte testa algo: a moldura com os 4 cantos mostra se
/// o tamanho configurado bate com o rolo; o código de barras testa as barras finas; a faixa da cabeça mostra ponto queimado.
/// Só entra o que o Windows leu (porta e driver ausentes não aparecem). Regra pura; o desenho fica em Platform.Windows.
/// Desenho: prancheta "7 · Etiqueta de teste" do canvas https://claude.ai/artifact/Wfnwh1Wp5sZ1o1pHHR2MMT.
/// </summary>
public static class TestPageContent
{
    /// <summary>O nome do trabalho na fila do Windows (é o que aparece no log do serviço de impressão).</summary>
    public const string DocumentName = "Automaxion - página de teste";

    /// <summary>A assinatura do autor no rodapé (um lugar só, para trocar fácil).</summary>
    public const string Credit = "Automaxion · criado por Abner Levino";

    /// <summary>Abaixo desta altura (mm) sai a etiqueta compacta; acima, a completa.</summary>
    public const double CompactBelowMm = 70;

    /// <param name="Compact">Rolo baixo: só o essencial e o código de barras ao lado.</param>
    /// <param name="Facts">Pares "o quê" → "valor", só com o que foi lido.</param>
    /// <param name="Protocol">Os 8 caracteres do atendimento (vira texto e código de barras); null = fora de um atendimento.</param>
    public sealed record TestLabel(bool Compact, string Title, string Lead, IReadOnlyList<(string Key, string Value)> Facts, string? Protocol, string Credit);

    public static TestLabel Label(string printerName, string? port, string? driver, string? protocol, DateTimeOffset now, double heightMm)
    {
        var compact = heightMm < CompactBelowMm;
        var facts = new List<(string, string)> { ("Impressora", printerName) };
        if (!string.IsNullOrWhiteSpace(port)) facts.Add(("Porta", port.Trim()));
        if (!string.IsNullOrWhiteSpace(driver)) facts.Add(("Driver", driver.Trim()));
        facts.Add(("Impresso em", now.ToString(compact ? "dd/MM/yyyy HH:mm" : "dd/MM/yyyy 'às' HH:mm", CultureInfo.InvariantCulture)));
        var code = protocol is { Length: > 0 } p && Code128.CanEncode(p) ? p : null;
        return new TestLabel(compact,
            compact ? "Impressora pronta" : "Sua impressora está pronta.",
            compact ? "Se você está lendo isto, ela imprime." : "Se você está lendo isto, o Windows e a impressora conversam.",
            facts, code, Credit);
    }
}
