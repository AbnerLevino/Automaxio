using System.Management;
using System.Runtime.InteropServices;
using AutomationPlatform.Diagnostics.Printing;

namespace AutomationPlatform.Platform.Windows;

/// <summary>
/// As ordens que o programa dá ao Windows sobre filas de impressão. É a única classe que ALTERA algo do sistema de
/// impressão. Retomar e renomear chamam UM método fixo do WMI (Win32_Printer) com o nome da fila já escapado; a página de
/// teste é um documento comum (<see cref="TestPagePrinter"/>); a padrão e o teste de permissão são do spooler (winspool).
/// Nenhum texto vindo de fora vira comando.
/// </summary>
public sealed class WmiPrinterControl : IPrinterControl, IPrinterSettings
{
    private const uint PrinterAccessAdminister = 0x4;

    public Task<ControlResult> ResumeAsync(string printerName, CancellationToken cancellationToken) =>
        Task.Run(() => Invoke(printerName, "Resume", null, cancellationToken), cancellationToken);

    /// <summary>Não usa o WMI (o <c>PrintTestPage</c> dele devolvia 5 e o trabalho era descartado): ver <see cref="TestPagePrinter"/>.</summary>
    public Task<ControlResult> PrintTestPageAsync(string printerName, CancellationToken cancellationToken) =>
        Task.Run(() => TestPagePrinter.Print(printerName, DateTimeOffset.Now), cancellationToken);

    /// <summary><c>Win32_Printer.RenamePrinter</c>: 0 = feito, 5 = sem permissão, 1801 = nome que o Windows não aceita.</summary>
    public Task<ControlResult> RenameAsync(string printerName, string newName, CancellationToken cancellationToken) =>
        Task.Run(() => Invoke(printerName, "RenamePrinter", [newName], cancellationToken), cancellationToken);

    /// <summary><c>SetDefaultPrinter</c> do spooler: a padrão do usuário que roda o programa.</summary>
    public Task<ControlResult> SetDefaultAsync(string printerName, CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (SetDefaultPrinter(printerName)) return new ControlResult(true);
        var code = Marshal.GetLastWin32Error();
        return new ControlResult(false, PrintErrors.Describe(code), AccessDenied: code == PrintErrors.AccessDenied);
    }, cancellationToken);

    /// <summary>Abre a fila pedindo o direito de administrá-la e fecha em seguida: nada é alterado. 5 = não pode; outro erro = não sei.</summary>
    public Task<bool?> CanAdministerAsync(string printerName, CancellationToken cancellationToken) => Task.Run<bool?>(() =>
    {
        var defaults = new PrinterDefaults { DesiredAccess = PrinterAccessAdminister };
        if (OpenPrinter(printerName, out var handle, ref defaults))
        {
            ClosePrinter(handle);
            return true;
        }
        return Marshal.GetLastWin32Error() == PrintErrors.AccessDenied ? false : null;
    }, cancellationToken);

    private static ControlResult Invoke(string printerName, string method, object[]? args, CancellationToken ct)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Printer WHERE Name = '{Escape(printerName)}'");
            using var results = searcher.Get();
            foreach (ManagementObject printer in results)
            {
                ct.ThrowIfCancellationRequested();
                using (printer)
                {
                    var code = Convert.ToUInt32(printer.InvokeMethod(method, args), System.Globalization.CultureInfo.InvariantCulture);
                    return code == 0
                        ? new ControlResult(true)
                        : new ControlResult(false, PrintErrors.Describe((int)code), AccessDenied: code == PrintErrors.AccessDenied);
                }
            }
            return new ControlResult(false, $"não encontrei a impressora '{printerName}'.");
        }
        catch (UnauthorizedAccessException ex)
        {
            return new ControlResult(false, ex.Message, AccessDenied: true);
        }
        catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.AccessDenied)
        {
            return new ControlResult(false, ex.Message, AccessDenied: true);
        }
        catch (ManagementException ex)
        {
            return new ControlResult(false, $"{ex.ErrorCode}: {ex.Message}");
        }
        catch (COMException ex)
        {
            return new ControlResult(false, ex.Message);
        }
    }

    /// <summary>Escapa o texto para um literal WQL entre aspas simples (barra invertida e aspas).</summary>
    public static string Escape(string value) => value.Replace("\\", "\\\\").Replace("'", "\\'");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PrinterDefaults
    {
        public string? pDatatype;
        public IntPtr pDevMode;
        public uint DesiredAccess;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenPrinterW")]
    private static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, ref PrinterDefaults pDefault);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetDefaultPrinterW")]
    private static extern bool SetDefaultPrinter(string pszPrinter);
}
