namespace AutomationPlatform.Diagnostics.Printing.Drivers;

public enum ConferenceOutcome
{
    /// <summary>Exatamente uma fila na porta do equipamento, com o driver do catálogo.</summary>
    Ready,
    /// <summary>A leitura funcionou, a porta é conhecida e nenhuma fila aponta para ela. É a ÚNICA resposta que permite criar a fila.</summary>
    NotFound,
    /// <summary>Uma fila na porta, com outro driver.</summary>
    DifferentDriver,
    /// <summary>Duas ou mais filas na mesma porta.</summary>
    Duplicated,
    /// <summary>A leitura das filas falhou ou a porta do equipamento não é conhecida: não sei.</summary>
    Unreadable
}

/// <summary>
/// O resultado da conferência. <paramref name="Queue"/> = a fila encontrada (Pronta ou Driver diferente);
/// <paramref name="QueuesOnPort"/> = os nomes de todas as filas daquela porta.
/// </summary>
public sealed record Conference(
    ConferenceOutcome Outcome, string? Port, PrinterStateInfo? Queue, IReadOnlyList<string> QueuesOnPort, string Detail)
{
    /// <summary>De onde veio a porta (só preenchido por <see cref="QueueConference.ReadAsync"/>); diz por que ela não é conhecida.</summary>
    public DevicePort? Device { get; init; }
}

/// <summary>
/// Confere se o Windows tem a fila certa para o equipamento: a fila que aponta para a porta USB dele, com o driver do catálogo.
/// Regra pura (só dados nas entradas). A regra mais importante: falha de leitura NUNCA vira "não encontrada", porque "não
/// encontrada" é o que autoriza o executor a criar uma fila; na dúvida, a resposta é <see cref="ConferenceOutcome.Unreadable"/>.
/// </summary>
public static class QueueConference
{
    /// <summary>Lê o Windows (filas e dispositivos USB, só leitura) e confere. O mesmo caminho para a instalação, o cartão e o executor.</summary>
    public static async Task<Conference> ReadAsync(
        IPrintSystemProvider system, IPrinterConnectionProvider connection, DriverModel model, CancellationToken cancellationToken,
        Identification.UsbIdentityTable? table = null)
    {
        var expected = model.Package?.QueueDriver
            ?? throw new ArgumentException($"O modelo '{model.Id}' não tem pacote de driver no catálogo.", nameof(model));
        var devices = await connection.GetUsbPrintDevicesAsync(cancellationToken);
        var port = UsbDevicePort.Locate(devices, model, table);
        var queues = await system.GetPrinterStatesAsync(cancellationToken);
        return Evaluate(queues, port, expected) with { Device = port };
    }

    public static Conference Evaluate(SourceResult<PrinterStateInfo> queues, DevicePort device, string expectedDriver)
    {
        if (device.Status != DevicePortStatus.Found || device.Port is not { } port)
            return new(ConferenceOutcome.Unreadable, null, null, [], $"não sei a porta do equipamento: {device.Detail}");
        if (!queues.IsConsulted)
            return new(ConferenceOutcome.Unreadable, port, null, [],
                $"não foi possível ler as filas de impressão ({queues.Detail ?? queues.Status.ToString()}).");

        var onPort = queues.Items
            .Where(q => string.Equals(q.PortName?.Trim(), port, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var names = onPort.Select(q => q.Name).ToList();

        switch (onPort.Count)
        {
            case 0:
                return new(ConferenceOutcome.NotFound, port, null, names, $"nenhuma fila de impressão aponta para a porta {port}.");
            case > 1:
                return new(ConferenceOutcome.Duplicated, port, null, names,
                    $"há {onPort.Count} filas na porta {port} ({string.Join(", ", names.Select(n => $"'{n}'"))}).");
        }

        var queue = onPort[0];
        return string.Equals(queue.DriverName?.Trim(), expectedDriver, StringComparison.OrdinalIgnoreCase)
            ? new(ConferenceOutcome.Ready, port, queue, names,
                $"a fila '{queue.Name}' está na porta {port} com o driver '{queue.DriverName}'.")
            : new(ConferenceOutcome.DifferentDriver, port, queue, names,
                $"a fila '{queue.Name}' está na porta {port}, mas usa o driver '{queue.DriverName ?? "não informado"}', não o '{expectedDriver}'.");
    }
}
