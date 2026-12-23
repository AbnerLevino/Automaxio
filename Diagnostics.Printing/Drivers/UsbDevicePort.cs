using AutomationPlatform.Diagnostics.Printing.Identification;

namespace AutomationPlatform.Diagnostics.Printing.Drivers;

public enum DevicePortStatus
{
    /// <summary>Exatamente um equipamento do modelo, conectado: <see cref="DevicePort.Port"/> é a porta dele.</summary>
    Found,
    /// <summary>A leitura funcionou e nenhum equipamento do modelo está conectado.</summary>
    NotConnected,
    /// <summary>Dois ou mais equipamentos do mesmo modelo conectados: não escolho nenhum.</summary>
    Ambiguous,
    /// <summary>A leitura dos dispositivos USB falhou: não sei.</summary>
    Unreadable
}

/// <summary>Onde está o equipamento do modelo. <see cref="Port"/> só vem com <see cref="DevicePortStatus.Found"/>.</summary>
public sealed record DevicePort(DevicePortStatus Status, string? Port, string Detail);

/// <summary>
/// Acha a porta USB (USB001, USB002...) do equipamento de um modelo do catálogo. Regra pura: recebe a leitura dos dispositivos
/// USB de impressão e só considera os PRESENTES cujo modelo vem do próprio equipamento (o ID IEEE 1284 ou o VID/PID pela
/// tabela), nunca do nome de uma fila. Serve à instalação do driver e ao executor elevado, que descobre a porta sozinho em
/// vez de recebê-la da janela.
/// </summary>
public static class UsbDevicePort
{
    public static DevicePort Locate(SourceResult<UsbPrintDeviceInfo> devices, DriverModel model, UsbIdentityTable? table = null)
    {
        if (!devices.IsConsulted)
            return new(DevicePortStatus.Unreadable, null,
                $"não foi possível ler os dispositivos USB ({devices.Detail ?? devices.Status.ToString()}).");

        // Sem filas na entrada, cada dispositivo presente sai identificado só pelo que ele mesmo envia.
        var ports = UsbPrinterIdentifier.IdentifyOrphans([], devices.Items, table ?? UsbIdentityTable.Default)
            .Where(d => d.Identified && model.Matches(d.ModelText, d.CatalogId))
            .Select(d => d.PortName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return ports.Count switch
        {
            0 => new(DevicePortStatus.NotConnected, null, $"a {model.DisplayName} não está conectada."),
            1 => new(DevicePortStatus.Found, ports[0], $"a {model.DisplayName} está na porta {ports[0]}."),
            _ => new(DevicePortStatus.Ambiguous, null,
                $"há {ports.Count} impressoras {model.DisplayName} conectadas ({string.Join(", ", ports)}); não escolho nenhuma.")
        };
    }
}
