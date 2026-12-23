using System.Text.RegularExpressions;

namespace AutomationPlatform.Diagnostics.Printing.Identification;

/// <summary>
/// As regras de identificação, sem Windows (só dados nas entradas), para serem testadas por inteiro.
/// Ordem de confiança: 1) o ID que a impressora envia; 2) VID/PID pela tabela; 3) o driver da fila.
/// Quando a ligação fila → dispositivo não é segura, não identifica: diz por quê.
/// </summary>
public static class UsbPrinterIdentifier
{
    private static readonly Regex UsbPort = new(@"^USB\d+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ComPort = new(@"^COM\d+:?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Identifica a impressora da fila. null = a fila não é de USB nem serial (rede, virtual, LPT, sem porta): fora do escopo.
    /// A ligação é pela PORTA que o Windows grava no dispositivo, nunca pelo nome.
    /// </summary>
    public static PrinterIdentification? Identify(
        PrinterStateInfo queue, IReadOnlyList<UsbPrintDeviceInfo> devices, UsbIdentityTable table)
    {
        var port = queue.PortName?.Trim();
        if (string.IsNullOrEmpty(port) || PrinterClassifier.IsVirtualPort(port)) return null;

        if (ComPort.IsMatch(port))
            return new PrinterIdentification(queue.Name, port, IdentificationStatus.SerialBridge);
        if (!UsbPort.IsMatch(port)) return null;

        var onPort = devices.Where(d => string.Equals(d.PortName, port, StringComparison.OrdinalIgnoreCase)).ToList();
        var present = onPort.Where(d => d.IsPresent).ToList();

        if (present.Count > 1) return new PrinterIdentification(queue.Name, port, IdentificationStatus.Ambiguous);
        if (present.Count == 0)
            return onPort.Count == 0
                ? new PrinterIdentification(queue.Name, port, IdentificationStatus.NotLinked)
                : new PrinterIdentification(queue.Name, port, IdentificationStatus.Disconnected, ErrorCode: onPort[0].ErrorCode);

        return IdentifyPresent(queue, port, present[0], table);
    }

    /// <summary>
    /// Dispositivos USB de impressora presentes cuja porta não bate com NENHUMA fila existente: "órfãos". É o caso
    /// real validado no ensaio com a Argox — o driver genérico (Usbprint.sys) liga sem erro e dá para ler o modelo,
    /// mas não existe fila (Win32_Printer) para o equipamento. Diferente do erro de código (ex.: 28): aqui o
    /// dispositivo está saudável, só falta o driver/fila do fabricante.
    /// </summary>
    public static IReadOnlyList<OrphanUsbDevice> IdentifyOrphans(
        IReadOnlyList<PrinterStateInfo> queues, IReadOnlyList<UsbPrintDeviceInfo> devices, UsbIdentityTable table)
    {
        var claimedPorts = queues
            .Select(q => q.PortName?.Trim())
            .Where(p => !string.IsNullOrEmpty(p))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return devices
            .Where(d => d.IsPresent && !claimedPorts.Contains(d.PortName))
            .Select(d => IdentifyOrphan(d, table))
            .ToList();
    }

    private static OrphanUsbDevice IdentifyOrphan(UsbPrintDeviceInfo device, UsbIdentityTable table)
    {
        // Mesma ordem de confiança do caso com fila: 1) o ID que a própria impressora envia; 2) VID/PID pela tabela.
        // Não há um 3º caminho (nome do driver da fila): sem fila, não existe driver nenhum para comparar.
        if (Ieee1284Id.TryRead(device.HardwareIds) is { } id)
            return new OrphanUsbDevice(device.PortName, true, IdentificationSource.Ieee1284,
                Model: id.Value, TextMayBeCut: id.MayBeCut, UsbVid: device.UsbVid, UsbPid: device.UsbPid);

        if (device.UsbVid is { } vid && device.UsbPid is { } pid && table.Find(vid, pid) is { } entry)
            return new OrphanUsbDevice(device.PortName, true, IdentificationSource.UsbVidPid,
                entry.Manufacturer, entry.Model, entry.CatalogId,
                UsbVid: device.UsbVid, UsbPid: device.UsbPid);

        return new OrphanUsbDevice(device.PortName, false, UsbVid: device.UsbVid, UsbPid: device.UsbPid);
    }

    private static PrinterIdentification IdentifyPresent(PrinterStateInfo queue, string port, UsbPrintDeviceInfo device, UsbIdentityTable table)
    {
        var driver = queue.DriverName;
        var driverNamesAModel = driver is not null && !ModelText.IsGenericDriver(driver);

        // A fila "discorda" quando o driver dela tem nome de modelo e esse nome não bate com o que o USB mostra.
        PrinterIdentification FromUsb(IdentificationSource source, string? manufacturer, string model, string? catalogId, bool cut, string compareText) =>
            new(queue.Name, port, IdentificationStatus.Identified, source, manufacturer, model, catalogId, cut,
                device.UsbVid, device.UsbPid, device.ErrorCode, driver,
                QueueDisagrees: driverNamesAModel && !ModelText.Consistent(compareText, cut, driver!));

        // 1) O ID que a própria impressora envia.
        if (Ieee1284Id.TryRead(device.HardwareIds) is { } id)
            return FromUsb(IdentificationSource.Ieee1284, null, id.Value, null, id.MayBeCut, id.Value);

        // 2) VID/PID, pela tabela.
        if (device.UsbVid is { } vid && device.UsbPid is { } pid && table.Find(vid, pid) is { } entry)
            return FromUsb(IdentificationSource.UsbVidPid, entry.Manufacturer, entry.Model, entry.CatalogId, false, $"{entry.Manufacturer} {entry.Model}");

        // 3) O driver da fila (um driver genérico não diz modelo nenhum).
        if (driverNamesAModel)
            return new(queue.Name, port, IdentificationStatus.Identified, IdentificationSource.QueueDriver, null, driver,
                UsbVid: device.UsbVid, UsbPid: device.UsbPid, ErrorCode: device.ErrorCode, QueueDriver: driver);

        return new(queue.Name, port, IdentificationStatus.NotIdentified, UsbVid: device.UsbVid, UsbPid: device.UsbPid,
            ErrorCode: device.ErrorCode, QueueDriver: driver);
    }
}

/// <summary>O texto do modelo dentro do ID de hardware USBPRINT\..., que o Windows monta a partir do ID IEEE 1284.</summary>
internal static class Ieee1284Id
{
    private const string Prefix = @"USBPRINT\";
    private const int WindowsLimit = 20;
    private static readonly Regex Checksum = new("[0-9A-Fa-f]{4}$", RegexOptions.Compiled);

    public readonly record struct Text(string Value, bool MayBeCut);

    /// <summary>
    /// <c>USBPRINT\ARGOX_OS-214_plus_PP8D5D</c> → "ARGOX OS-214 plus PP": tira o prefixo, os 4 dígitos finais (soma de
    /// verificação que o Windows acrescenta) e troca "_" por espaço. Fabricante e modelo vêm colados, sem separador
    /// confiável, então não são separados. O texto vem cortado em 20 caracteres (visto no ensaio com a Argox).
    /// </summary>
    public static Text? TryRead(IReadOnlyList<string>? hardwareIds)
    {
        var raw = hardwareIds?.FirstOrDefault(h => h.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase));
        if (raw is null) return null;

        var body = raw[Prefix.Length..];
        if (body.Length > 4 && Checksum.IsMatch(body)) body = body[..^4];
        var text = body.Replace('_', ' ').Trim();
        return text.Length == 0 ? null : new Text(text, body.Length >= WindowsLimit);
    }
}

/// <summary>Comparação de textos de modelo: "o USB mostra o mesmo modelo que a fila diz?".</summary>
internal static class ModelText
{
    // Drivers que servem a vários modelos: o nome deles não diz qual é o equipamento.
    private static readonly string[] GenericMarks =
        ["generic", "genéric", "generico", "microsoft", "universal", "class driver", "text only", "unidrv"];

    public static bool IsGenericDriver(string driver) =>
        string.IsNullOrWhiteSpace(driver) || GenericMarks.Any(m => driver.Contains(m, StringComparison.OrdinalIgnoreCase));

    private static string[] Tokens(string text) =>
        text.Split([' ', '_', '/', '(', ')', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Replace("-", "").ToLowerInvariant())
            .Where(t => t.Length > 0).ToArray();

    /// <summary>
    /// true = todas as palavras do texto do USB aparecem no nome do driver. Se o texto pode estar cortado, a última
    /// palavra só precisa ser o começo de alguma palavra do driver ("pp" → "ppla").
    /// </summary>
    public static bool Consistent(string usbText, bool usbMayBeCut, string driverName)
    {
        var usb = Tokens(usbText);
        var driver = Tokens(driverName);
        for (var i = 0; i < usb.Length; i++)
        {
            var isLast = i == usb.Length - 1;
            var found = isLast && usbMayBeCut
                ? driver.Any(d => d.StartsWith(usb[i], StringComparison.Ordinal))
                : driver.Contains(usb[i]);
            if (!found) return false;
        }
        return true;
    }
}
