using AutomationPlatform.Diagnostics.Printing;

namespace AutomationPlatform.Tests;

/// <summary>Provedor falso da conexão das impressoras: devolve o que o teste mandar.</summary>
internal sealed class FakePrinterConnectionProvider : IPrinterConnectionProvider
{
    public SourceResult<UsbPrintDeviceInfo> UsbDevices { get; set; } = SourceResult<UsbPrintDeviceInfo>.Ok([]);

    public SourceResult<UsbProblemDeviceInfo> ProblemDevices { get; set; } = SourceResult<UsbProblemDeviceInfo>.Ok([]);

    public Task<SourceResult<UsbProblemDeviceInfo>> GetUsbDevicesWithErrorAsync(CancellationToken cancellationToken) =>
        Task.FromResult(ProblemDevices);

    public Task<SourceResult<UsbPrintDeviceInfo>> GetUsbPrintDevicesAsync(CancellationToken cancellationToken) =>
        Task.FromResult(UsbDevices);
}
