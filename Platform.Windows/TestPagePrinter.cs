using System.ComponentModel;
using System.Drawing;
using System.Drawing.Printing;
using AutomationPlatform.Diagnostics.Printing;

namespace AutomationPlatform.Platform.Windows;

/// <summary>
/// Imprime a página de teste do Automaxion como o usuário comum, do mesmo jeito que o Bloco de Notas imprime: abre um documento
/// na fila, desenha três linhas pequenas no canto superior esquerdo e fecha. Usa o papel padrão da própria fila (não troca
/// tamanho, bandeja nem nada da configuração). Substitui o <c>Win32_Printer.PrintTestPage</c> do WMI, que no teste real de
/// 2026-12-23 devolveu 5 (acesso negado) e teve o trabalho descartado pelo Windows.
/// <para>Sucesso aqui quer dizer só "o Windows aceitou o trabalho na fila"; se o papel saiu, só a pessoa vê.</para>
/// </summary>
public static class TestPagePrinter
{
    private const float MarginMm = 2f;
    private const float FontPoints = 8f;

    /// <param name="printToFile">Só para conferência em desenvolvimento: grava a saída neste arquivo em vez de mandar ao aparelho.</param>
    public static ControlResult Print(string printerName, DateTimeOffset now, string? printToFile = null)
    {
        using var document = new PrintDocument();
        document.DocumentName = TestPageContent.DocumentName;
        document.PrintController = new StandardPrintController();   // sem a janelinha "Imprimindo página 1 de 1"
        document.PrinterSettings.PrinterName = printerName;
        if (!document.PrinterSettings.IsValid) return new ControlResult(false, $"não encontrei a impressora '{printerName}'.");
        if (printToFile is not null)
        {
            document.PrinterSettings.PrintToFile = true;
            document.PrinterSettings.PrintFileName = printToFile;
        }

        var lines = TestPageContent.Lines(printerName, now);
        document.PrintPage += (_, e) =>
        {
            var graphics = e.Graphics!;
            graphics.PageUnit = GraphicsUnit.Millimeter;
            using var font = new Font("Arial", FontPoints, FontStyle.Regular, GraphicsUnit.Point);
            // A origem já é o canto da área imprimível; a largura vem do papel padrão da fila, e o texto quebra dentro dela.
            var width = Math.Max(10f, e.PageSettings.PrintableArea.Width * 25.4f / 100f - 2 * MarginMm);
            var y = MarginMm;
            foreach (var line in lines)
            {
                var size = graphics.MeasureString(line, font, (int)width);
                graphics.DrawString(line, font, Brushes.Black, new RectangleF(MarginMm, y, width, size.Height));
                y += size.Height;
            }
            e.HasMorePages = false;
        };

        try
        {
            document.Print();
            return new ControlResult(true, $"a página de teste entrou na fila '{printerName}'.");
        }
        catch (Win32Exception ex)
        {
            return new ControlResult(false, PrintErrors.Describe(ex.NativeErrorCode), AccessDenied: ex.NativeErrorCode == PrintErrors.AccessDenied);
        }
        catch (InvalidPrinterException)
        {
            return new ControlResult(false, $"não encontrei a impressora '{printerName}'.");
        }
    }
}

/// <summary>Os códigos de erro do Windows que aparecem ao imprimir, com o significado em português (não só o número).</summary>
public static class PrintErrors
{
    public const int AccessDenied = 5;

    public static string Describe(int code) => code switch
    {
        AccessDenied => "o Windows recusou a impressão (código 5: acesso negado).",
        1223 => "a impressão foi cancelada (código 1223).",
        1801 => "o Windows não reconhece esse nome de impressora (código 1801).",
        1804 => "a impressora não aceita esse tipo de dado (código 1804).",
        1905 => "a impressora foi removida do Windows (código 1905).",
        3012 => "não encontrei a impressora (código 3012).",
        _ => $"o Windows respondeu com o código {code}: {new Win32Exception(code).Message.TrimEnd('.')}."
    };
}
