using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing.Identification;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>O resultado das sete verificações, coletado de uma vez para ser cruzado.</summary>
public sealed record PrintingSnapshot(
    CheckResult<ServiceInfo> Spooler,
    CheckResult<IReadOnlyList<PrinterAssessment>> PrinterState,
    CheckResult<IReadOnlyList<PrinterQueueSummary>> Queue,
    CheckResult<IReadOnlyList<PrintDeviceInfo>> DeviceError,
    CheckResult<DefaultPrinterFacts> DefaultPrinter,
    CheckResult<IReadOnlyList<PrinterPortInfo>> Port,
    CheckResult<IReadOnlyList<PrinterDriverFacts>> Driver,
    UsbIdentificationFacts? Identification = null)
{
    /// <summary>Todas as verificações, com o prefixo usado nos ids das evidências.</summary>
    internal IEnumerable<(string Key, string Label, CheckVerdict Verdict, string Summary,
        IReadOnlyList<Evidence> Evidence, IReadOnlyList<DataSourceResult> Sources, IReadOnlyList<string> Limitations)> Parts()
    {
        yield return (PrintingSteps.Spooler.Key, PrintingSteps.Spooler.Label, Spooler.Verdict, Spooler.Summary, Spooler.Evidence, Spooler.Sources, Spooler.Limitations);
        yield return (PrintingSteps.PrinterState.Key, PrintingSteps.PrinterState.Label, PrinterState.Verdict, PrinterState.Summary, PrinterState.Evidence, PrinterState.Sources, PrinterState.Limitations);
        yield return (PrintingSteps.Queue.Key, PrintingSteps.Queue.Label, Queue.Verdict, Queue.Summary, Queue.Evidence, Queue.Sources, Queue.Limitations);
        yield return (PrintingSteps.DeviceError.Key, PrintingSteps.DeviceError.Label, DeviceError.Verdict, DeviceError.Summary, DeviceError.Evidence, DeviceError.Sources, DeviceError.Limitations);
        yield return (PrintingSteps.DefaultPrinter.Key, PrintingSteps.DefaultPrinter.Label, DefaultPrinter.Verdict, DefaultPrinter.Summary, DefaultPrinter.Evidence, DefaultPrinter.Sources, DefaultPrinter.Limitations);
        yield return (PrintingSteps.Port.Key, PrintingSteps.Port.Label, Port.Verdict, Port.Summary, Port.Evidence, Port.Sources, Port.Limitations);
        yield return (PrintingSteps.Driver.Key, PrintingSteps.Driver.Label, Driver.Verdict, Driver.Summary, Driver.Evidence, Driver.Sources, Driver.Limitations);
    }
}

/// <summary>Roda as sete verificações, uma de cada vez (a narração sai na ordem), e devolve o conjunto.</summary>
public sealed class PrintingSnapshotCollector(
    ICheck<ServiceInfo> spooler,
    ICheck<IReadOnlyList<PrinterAssessment>> printerState,
    ICheck<IReadOnlyList<PrinterQueueSummary>> queue,
    ICheck<IReadOnlyList<PrintDeviceInfo>> deviceError,
    ICheck<DefaultPrinterFacts> defaultPrinter,
    ICheck<IReadOnlyList<PrinterPortInfo>> port,
    ICheck<IReadOnlyList<PrinterDriverFacts>> driver,
    ICheck<UsbIdentificationFacts>? identification = null)
{
    /// <param name="connection">Quando informado, a verificação "Dispositivos" também identifica o modelo das impressoras USB.</param>
    public static PrintingSnapshotCollector Create(
        IPrintSystemProvider system, IPrintDeviceProvider devices, IPrinterConnectionProvider? connection = null) =>
        new(new SpoolerCheck(system), new PrinterStateCheck(system), new QueueCheck(system),
            new DeviceErrorCheck(devices), new DefaultPrinterCheck(system), new PortCheck(system), new DriverCheck(system),
            connection is null ? null : new PrinterIdentificationCheck(system, connection));

    /// <param name="events">Quando informado, recebe uma etapa por verificação e as impressoras achadas, para a tela desenhar.</param>
    public async Task<PrintingSnapshot> CollectAsync(
        IProgress<DiagnosticProgress> progress, CancellationToken cancellationToken, IProgress<GuidedEvent>? events = null)
    {
        var spoolerResult = await Step(PrintingSteps.Spooler, spooler, progress, events, cancellationToken);
        var stateResult = await Step(PrintingSteps.PrinterState, printerState, progress, events, cancellationToken);
        events?.Report(new PrintersFound(CardsFrom(stateResult)));
        var queueResult = await Step(PrintingSteps.Queue, queue, progress, events, cancellationToken);
        var (deviceResult, identified) = await DeviceStep(progress, events, cancellationToken);
        var defaultResult = await Step(PrintingSteps.DefaultPrinter, defaultPrinter, progress, events, cancellationToken);
        var portResult = await Step(PrintingSteps.Port, port, progress, events, cancellationToken);
        var driverResult = await Step(PrintingSteps.Driver, driver, progress, events, cancellationToken);
        if (driverResult.Facts is { } drivers)
            events?.Report(new PrinterDriversFound(drivers.Where(d => !d.IsVirtual)
                .Select(d => new PrinterDriverCard(d.PrinterName, d.DriverName, d.DriverVersion, d.Manufacturer)).ToList()));
        return new(spoolerResult, stateResult, queueResult, deviceResult, defaultResult, portResult, driverResult, identified);
    }

    /// <summary>
    /// "Dispositivos de impressão": o erro reportado pelo Windows e, quando há como ler, o modelo de cada impressora USB.
    /// As duas leituras viram UMA etapa na tela (continua "4 de 7").
    /// </summary>
    private async Task<(CheckResult<IReadOnlyList<PrintDeviceInfo>> Result, UsbIdentificationFacts? Identified)> DeviceStep(
        IProgress<DiagnosticProgress> progress, IProgress<GuidedEvent>? events, CancellationToken cancellationToken)
    {
        var step = PrintingSteps.DeviceError;
        events?.Report(new StepStarted(step.Key, step.Label, PrintingSteps.Total));
        var result = await deviceError.RunAsync(progress, cancellationToken);
        UsbIdentificationFacts? identified = null;
        if (identification is not null)
        {
            var found = await identification.RunAsync(progress, cancellationToken);
            result = PrinterIdentificationCheck.MergeInto(result, found);
            identified = found.Facts;
            ReportConnections(events, found.Facts?.Printers ?? []);
        }
        events?.Report(new StepFinished(step.Key, step.Label, result.Verdict, result.Summary, PrintingSteps.DetailOf(step.Key, result.Evidence)));
        return (result, identified);
    }

    /// <summary>
    /// A leitura leve que vem ANTES das verificações, para a pessoa escolher a impressora: as filas, a porta de cada uma,
    /// nas USB o modelo que o USB mostra, e também os equipamentos USB identificados SEM fila nenhuma (órfãos — ver
    /// <see cref="OrphanUsbDevice"/>), para que uma impressora nunca instalada apareça como opção. Só lê (as mesmas
    /// fontes das verificações); não conclui nada sobre o estado delas.
    /// </summary>
    public async Task<IReadOnlyList<ListedPrinter>> ListPrintersAsync(
        IProgress<DiagnosticProgress> progress, IProgress<GuidedEvent>? events, CancellationToken cancellationToken)
    {
        var state = await printerState.RunAsync(progress, cancellationToken);
        var queues = state.Facts ?? [];
        IReadOnlyList<PrinterIdentification> identified = [];
        IReadOnlyList<OrphanUsbDevice> orphans = [];
        // Roda mesmo com 0 filas: é exatamente o caso de uma impressora nunca instalada (nada para listar sem isso).
        if (identification is not null)
        {
            var found = await identification.RunAsync(progress, cancellationToken);
            identified = found.Facts?.Printers ?? [];
            orphans = found.Facts?.Orphans ?? [];
            ReportConnections(events, identified);
        }

        List<ListedPrinter> listed = [.. queues.Select(a => new ListedPrinter(
            a.Printer.Name, a.Printer.PortName, a.IsVirtual, a.Printer.IsDefault == true,
            identified.FirstOrDefault(i => string.Equals(i.PrinterName, a.Printer.Name, StringComparison.OrdinalIgnoreCase))))];
        listed.AddRange(orphans.Select(ListedPrinter.ForOrphan));
        return listed;
    }

    // O que já foi dito, por fila: a lista e a verificação leem o mesmo, e o relatório não precisa do mesmo fato duas vezes.
    private readonly Dictionary<string, string> _reportedConnections = new(StringComparer.OrdinalIgnoreCase);

    private void ReportConnections(IProgress<GuidedEvent>? events, IReadOnlyList<PrinterIdentification> printers)
    {
        foreach (var p in printers)
        {
            var said = p.Describe();
            if (_reportedConnections.TryGetValue(p.PrinterName, out var before) && before == said) continue;
            _reportedConnections[p.PrinterName] = said;
            events?.Report(new ConnectionChecked(said, ConnectionData(p), p.ToCard()));
        }
    }
    private static IReadOnlyDictionary<string, string> ConnectionData(PrinterIdentification p) =>
        GuidedTimeline.D("type", "connection-check", "printer", p.PrinterName, "port", p.PortName, "status", p.Status.ToString(),
            "source", p.Source?.ToString(), "model", p.ModelText is { Length: > 0 } m ? m : null, "catalogId", p.CatalogId,
            "textMayBeCut", p.TextMayBeCut ? "true" : null, "vid", p.UsbVid, "pid", p.UsbPid,
            "errorCode", p.ErrorCode?.ToString(), "queueDriver", p.QueueDriver, "queueDisagrees", p.QueueDisagrees ? "true" : null);

    private static async Task<CheckResult<T>> Step<T>(
        (string Key, string Label) step, ICheck<T> check,
        IProgress<DiagnosticProgress> progress, IProgress<GuidedEvent>? events, CancellationToken cancellationToken)
    {
        events?.Report(new StepStarted(step.Key, step.Label, PrintingSteps.Total));
        var result = await check.RunAsync(progress, cancellationToken);
        events?.Report(new StepFinished(step.Key, step.Label, result.Verdict, result.Summary, PrintingSteps.DetailOf(step.Key, result.Evidence)));
        return result;
    }

    /// <summary>Os cartões iniciais: o estado vem só do que o Windows reportou sobre cada fila.</summary>
    private static List<PrinterCard> CardsFrom(CheckResult<IReadOnlyList<PrinterAssessment>> state) =>
        (state.Facts ?? []).Select(a => new PrinterCard(
            a.Printer.Name, a.IsVirtual, a.Printer.IsDefault,
            a.HasIssue ? PrinterCardState.Problem : PrinterCardState.Unknown,
            a.Paused ? "pausada" : a.Offline ? "offline" : a.EquipmentError ?? "ainda verificando")).ToList();
}

/// <summary>Chave e nome de cada verificação. Usados no relatório (prefixo das evidências) e nos eventos da tela.</summary>
internal static class PrintingSteps
{
    public static readonly (string Key, string Label) Spooler = ("spooler", "Serviço de impressão");
    public static readonly (string Key, string Label) PrinterState = ("state", "Estado das impressoras");
    public static readonly (string Key, string Label) Queue = ("queue", "Fila de impressão");
    public static readonly (string Key, string Label) DeviceError = ("device", "Dispositivos de impressão");
    public static readonly (string Key, string Label) DefaultPrinter = ("default", "Impressora padrão");
    public static readonly (string Key, string Label) Port = ("port", "Portas");
    public static readonly (string Key, string Label) Driver = ("driver", "Driver de impressão");

    /// <summary>
    /// O comando equivalente de cada verificação: a mesma consulta que o programa faz (a do provedor WMI), escrita como
    /// PowerShell para o usuário entender. Tabela fixa; é só para ler, o programa nunca a executa como texto.
    /// </summary>
    private static readonly Dictionary<string, string> Commands = new()
    {
        [Spooler.Key] = "Get-CimInstance -Query \"SELECT Name, State, StartMode FROM Win32_Service WHERE Name = 'Spooler'\"",
        [PrinterState.Key] = "Get-CimInstance -Query \"SELECT Name, PortName, WorkOffline, ExtendedPrinterStatus, DetectedErrorState, Default, DriverName FROM Win32_Printer\"",
        [Queue.Key] = "Get-CimInstance -Query \"SELECT Name, StatusMask FROM Win32_PrintJob\"",
        [DeviceError.Key] = "Get-CimInstance -Query \"SELECT Name, DeviceID, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPClass = 'Printer' OR PNPClass = 'PrintQueue' OR Service = 'usbprint'\"" +
            "\nGet-PnpDevice | Where-Object InstanceId -like 'USBPRINT\\*'   # inclui os desconectados; a porta fica em Enum\\USBPRINT\\...\\Device Parameters",
        [DefaultPrinter.Key] = "Get-CimInstance -Query \"SELECT Name, Default FROM Win32_Printer\"",
        [Port.Key] = "Get-CimInstance -Query \"SELECT Name, PortName FROM Win32_Printer\"",
        [Driver.Key] = "Get-CimInstance -Namespace root/StandardCimv2 -Query \"SELECT Name, Manufacturer, DriverVersion, PrinterEnvironment FROM MSFT_PrinterDriver\""
    };

    /// <summary>Quantas verificações o conjunto tem (a tela mostra "3 de 7").</summary>
    public const int Total = 7;

    private const int MaxValueLines = 6;

    /// <summary>O detalhe de uma verificação para o "Ver mais": o comando equivalente e o que foi lido (a evidência, em linhas).</summary>
    public static StepDetail? DetailOf(string key, IReadOnlyList<Evidence> evidence)
    {
        if (!Commands.TryGetValue(key, out var command)) return null;
        var lines = evidence.Select(e => e.Description).ToList();
        var value = lines.Count == 0 ? null
            : string.Join("\n", lines.Take(MaxValueLines)) + (lines.Count > MaxValueLines ? $"\n… e mais {lines.Count - MaxValueLines}" : "");
        return new StepDetail(command, value);
    }
}
