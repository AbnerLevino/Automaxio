using System.Security;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using Microsoft.Win32;

namespace AutomationPlatform.Platform.Windows;

/// <summary>
/// Lê o estado do sistema de impressão (serviço, fila, impressoras) via WMI.
/// Somente leitura: só consultas SELECT, pedindo apenas as colunas necessárias
/// (nunca nomes de documentos).
/// </summary>
public sealed class WmiPrintSystemProvider : IPrintSystemProvider
{
    private const string SpoolerQuery = "SELECT Name, State, StartMode FROM Win32_Service WHERE Name = 'Spooler'";

    // Sem Document, Owner ou qualquer coluna que identifique conteúdo ou pessoa.
    private const string JobsQuery = "SELECT Name, StatusMask FROM Win32_PrintJob";

    private const string NetworkPortsQuery = "SELECT Name, HostAddress, PortNumber FROM Win32_TCPIPPrinterPort";

    private const string DefaultModeKey = @"Software\Microsoft\Windows NT\CurrentVersion\Windows";

    private const string PrinterStatesQuery =
        "SELECT Name, PortName, WorkOffline, ExtendedPrinterStatus, DetectedErrorState, Default, DriverName FROM Win32_Printer";

    // Win32_PrinterDriver.Version é só o TIPO do driver (3 ou 4), não a versão. A versão do pacote está aqui,
    // no mesmo lugar de onde o Get-PrinterDriver do Windows lê.
    private const string DriversScope = @"root\StandardCimv2";
    private const string DriversQuery = "SELECT Name, Manufacturer, DriverVersion, PrinterEnvironment FROM MSFT_PrinterDriver";

    public Task<SourceResult<PrinterDriverInfo>> GetPrinterDriversAsync(CancellationToken cancellationToken) =>
        Task.Run(() => WmiQuery.Run(DriversScope, DriversQuery, cancellationToken, o => new PrinterDriverInfo(
            o["Name"]?.ToString() ?? "(sem nome)",
            o["Manufacturer"]?.ToString(),
            DriverVersionText(o["DriverVersion"]),
            o["PrinterEnvironment"]?.ToString())),
            cancellationToken);

    /// <summary>
    /// A versão vem num número de 64 bits com quatro partes de 16 bits (maior.menor.compilação.revisão),
    /// o mesmo formato das versões de arquivo do Windows. 0 = não informada.
    /// </summary>
    public static string? DriverVersionText(object? raw)
    {
        if (raw is null) return null;
        var packed = Convert.ToUInt64(raw);
        if (packed == 0) return null;
        return $"{(packed >> 48) & 0xFFFF}.{(packed >> 32) & 0xFFFF}.{(packed >> 16) & 0xFFFF}.{packed & 0xFFFF}";
    }

    public Task<SourceResult<ServiceInfo>> GetSpoolerServiceAsync(CancellationToken cancellationToken) =>
        Task.Run(() => WmiQuery.Run(SpoolerQuery, cancellationToken, o => new ServiceInfo(
            o["Name"]?.ToString() ?? "Spooler",
            ServiceStateParser.Parse(o["State"]?.ToString()),
            o["StartMode"]?.ToString())),
            cancellationToken);

    public Task<SourceResult<PrintJobInfo>> GetPrintJobsAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            var raw = WmiQuery.Run(JobsQuery, cancellationToken, o => (
                Name: PrintJobNameParser.Parse(o["Name"]?.ToString()),
                Mask: o["StatusMask"] is null ? (uint?)null : Convert.ToUInt32(o["StatusMask"])));

            if (!raw.IsConsulted) return SourceResult<PrintJobInfo>.Fail(raw.Status, raw.Detail ?? "");

            // Um nome que não segue "fila, número" é descartado: melhor ignorar do que inventar a fila.
            var jobs = raw.Items
                .Where(j => j.Name is not null)
                .Select(j => new PrintJobInfo(j.Name!.Value.PrinterName, j.Name.Value.JobId, (PrintJobStatus?)j.Mask))
                .ToList();
            return SourceResult<PrintJobInfo>.Ok(jobs);
        }, cancellationToken);

    public Task<SourceResult<DefaultPrinterModeInfo>> GetDefaultPrinterModeAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            try
            {
                // LegacyDefaultPrinterMode = 1: o usuário fixou a padrão. Ausente ou 0: o Windows a gerencia.
                using var key = Registry.CurrentUser.OpenSubKey(DefaultModeKey);
                var fixedByUser = key?.GetValue("LegacyDefaultPrinterMode") is int value && value == 1;
                return SourceResult<DefaultPrinterModeInfo>.Ok([new DefaultPrinterModeInfo(!fixedByUser)]);
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
            {
                return SourceResult<DefaultPrinterModeInfo>.Fail(SourceStatus.PermissionDenied, ex.Message);
            }
            catch (IOException ex)
            {
                return SourceResult<DefaultPrinterModeInfo>.Fail(SourceStatus.Unavailable, ex.Message);
            }
        }, cancellationToken);

    public Task<SourceResult<NetworkPortInfo>> GetNetworkPortsAsync(CancellationToken cancellationToken) =>
        Task.Run(() => WmiQuery.Run(NetworkPortsQuery, cancellationToken, o => new NetworkPortInfo(
            o["Name"]?.ToString() ?? "(sem nome)",
            o["HostAddress"]?.ToString(),
            o["PortNumber"] is null ? null : Convert.ToInt32(o["PortNumber"]))),
            cancellationToken);

    public Task<SourceResult<PrinterStateInfo>> GetPrinterStatesAsync(CancellationToken cancellationToken) =>
        Task.Run(() => WmiQuery.Run(PrinterStatesQuery, cancellationToken, o => new PrinterStateInfo(
            o["Name"]?.ToString() ?? "(sem nome)",
            o["PortName"]?.ToString(),
            o["WorkOffline"] is null ? null : Convert.ToBoolean(o["WorkOffline"]),
            o["ExtendedPrinterStatus"] is null ? null : Convert.ToInt32(o["ExtendedPrinterStatus"]),
            o["DetectedErrorState"] is null ? null : Convert.ToInt32(o["DetectedErrorState"]),
            o["Default"] is null ? null : Convert.ToBoolean(o["Default"]),
            o["DriverName"]?.ToString())),
            cancellationToken);
}
