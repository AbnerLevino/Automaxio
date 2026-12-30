using System.ComponentModel;
using System.Drawing;
using System.Drawing.Printing;
using AutomationPlatform.Diagnostics.Printing;

namespace AutomationPlatform.Platform.Windows;

/// <summary>
/// Imprime a etiqueta (ou folha) de teste do Automaxion como o usuário comum, do mesmo jeito que o Bloco de Notas imprime: abre
/// um documento na fila, desenha a etiqueta (<see cref="TestLabelRenderer"/>) na área de impressão que o driver informa e fecha.
/// Usa o papel padrão da própria fila (não troca tamanho, bandeja nem nada da configuração). Substitui o
/// <c>Win32_Printer.PrintTestPage</c> do WMI, que no teste real de 2026-12-23 devolveu 5 (acesso negado).
/// <para>Sucesso aqui quer dizer só "o Windows aceitou o trabalho na fila"; se o papel saiu, só a pessoa vê.</para>
/// </summary>
public static class TestPagePrinter
{
    /// <summary>O protocolo do atendimento em andamento (a janela informa); vai na etiqueta em texto e em código de barras.</summary>
    public static string? CurrentProtocol { get; set; }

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

        var (port, driver) = ReadQueue(printerName);
        var protocol = CurrentProtocol;
        document.PrintPage += (_, e) =>
        {
            // A origem já é o canto da área imprimível; o tamanho vem do papel padrão da fila (centésimos de polegada → mm).
            var width = e.PageSettings.PrintableArea.Width * 25.4f / 100f;
            var height = e.PageSettings.PrintableArea.Height * 25.4f / 100f;
            var label = TestPageContent.Label(printerName, port, driver, protocol, now, height);
            TestLabelRenderer.Draw(e.Graphics!, label, width, height);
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

    /// <summary>Porta e driver da fila, lidos agora do Windows (só leitura); o que não der para ler fica de fora da etiqueta.</summary>
    private static (string? Port, string? Driver) ReadQueue(string printerName)
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                $"SELECT PortName, DriverName FROM Win32_Printer WHERE Name = '{WmiPrinterControl.Escape(printerName)}'");
            foreach (System.Management.ManagementObject queue in searcher.Get())
                using (queue)
                    return (queue["PortName"] as string, queue["DriverName"] as string);
        }
        catch (System.Management.ManagementException) { }
        catch (System.Runtime.InteropServices.COMException) { }
        return (null, null);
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
