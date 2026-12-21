using AutomationPlatform.Diagnostics.Printing;

namespace AutomationPlatform.Tests;

/// <summary>Provedor falso da conexão das impressoras: devolve o que o teste mandar.</summary>
internal sealed class FakePrinterConnectionProvider : IPrinterConnectionProvider
{
    public SourceResult<UsbPrintDeviceInfo> UsbDevices { get; set; } = SourceResult<UsbPrintDeviceInfo>.Ok([]);

    public Task<SourceResult<UsbPrintDeviceInfo>> GetUsbPrintDevicesAsync(CancellationToken cancellationToken) =>
        Task.FromResult(UsbDevices);
}
