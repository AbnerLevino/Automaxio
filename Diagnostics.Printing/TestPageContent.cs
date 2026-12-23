using System.Globalization;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// O que vai escrito na página de teste do Automaxion. Pouco texto, para caber até numa etiqueta pequena: quem lê sabe de onde
/// veio a folha, para qual fila foi e quando. Regra pura (o desenho na folha fica em Platform.Windows).
/// </summary>
public static class TestPageContent
{
    /// <summary>O nome do trabalho na fila do Windows (é o que aparece no log do serviço de impressão).</summary>
    public const string DocumentName = "Automaxion - página de teste";

    public static IReadOnlyList<string> Lines(string printerName, DateTimeOffset now) =>
    [
        "Automaxion - teste de impressão",
        $"Impressora: {printerName}",
        now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
    ];
}
