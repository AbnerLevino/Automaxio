using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Identification;
using AutomationPlatform.Platform.Windows;

namespace AutomationPlatform.Tests;

/// <summary>A identificação ligada à verificação "Dispositivos de impressão", ao relatório e ao --demo.</summary>
public class PrinterIdentificationCheckTests
{
    private const string Queue = "Argox OS-214 plus series PPLA";

    private static UsbPrintDeviceInfo Argox(bool present = true, int? error = 0) =>
        new("USB002", "Argox", present, null, null, error, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A");

    private static (GuidedWorld World, FakePrinterConnectionProvider Connection) Setup(string? driver = Queue, string port = "USB002")
    {
        var world = new GuidedWorld();
        world.Printers(new PrinterStateInfo(Queue, port, false, 3, 2, true, driver));
        var connection = new FakePrinterConnectionProvider { UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([Argox()]) };
        return (world, connection);
    }

    private static async Task<(PrintingSnapshot Snapshot, ScenarioAnalysis Analysis, EventLog Events)> Analyze(
        GuidedWorld world, FakePrinterConnectionProvider? connection)
    {
        var events = new EventLog();
        var (snapshot, analysis) = await NotPrintingScenario.Create(world.Sys, world.Dev, connection)
            .AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None, events);
        return (snapshot, analysis, events);
    }

    [Fact]
    public async Task A_verificacao_de_dispositivo_mostra_o_modelo_e_de_onde_veio()
    {
        var (world, connection) = Setup();

        var (snapshot, _, events) = await Analyze(world, connection);

        var finished = events.Of<StepFinished>().Single(s => s.Key == "device");
        Assert.Contains("modelo \"ARGOX OS-214 plus PP\"", finished.Detail!.ValueRead);
        Assert.Contains("ID que a própria impressora envia (IEEE 1284)", finished.Detail.ValueRead);
        Assert.Contains("Get-PnpDevice", finished.Detail.EquivalentCommand);
        Assert.Equal(IdentificationSource.Ieee1284, snapshot.Identification!.Printers.Single().Source);
    }

    [Fact]
    public async Task Sem_provedor_de_conexao_a_verificacao_continua_como_era()
    {
        var (world, _) = Setup();

        var (snapshot, _, events) = await Analyze(world, connection: null);

        Assert.Null(snapshot.Identification);
        Assert.DoesNotContain(events.Of<ConnectionChecked>(), _ => true);
        Assert.DoesNotContain("modelo", snapshot.DeviceError.Evidence.Select(e => e.Description).First());
    }

    [Fact]
    public async Task Cada_impressora_gera_um_fato_com_dados_para_o_relatorio()
    {
        var (world, connection) = Setup();

        var (_, _, events) = await Analyze(world, connection);

        var note = events.Of<ConnectionChecked>().Single();
        Assert.Equal("connection-check", note.Data["type"]);
        Assert.Equal("USB002", note.Data["port"]);
        Assert.Equal("Identified", note.Data["status"]);
        Assert.Equal("Ieee1284", note.Data["source"]);
        Assert.Equal("ARGOX OS-214 plus PP", note.Data["model"]);
        Assert.Equal("1664", note.Data["vid"]);
        Assert.Equal("019A", note.Data["pid"]);
    }

    [Fact]
    public async Task O_fato_vai_para_a_linha_do_tempo_como_observacao_tecnica_com_dados()
    {
        var (world, connection) = Setup();
        var timeline = new GuidedTimeline(TimeProvider.System);

        var events = timeline.Wrap(new EventLog());
        await NotPrintingScenario.Create(world.Sys, world.Dev, connection)
            .AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None, events);

        var entry = timeline.Snapshot().Single(e => e.Data is { } d && d.TryGetValue("type", out var t) && t == "connection-check");
        Assert.Equal(AutomationPlatform.Contracts.TimelineKind.TechnicalNote, entry.Kind);
        Assert.Equal("Identified", entry.Data!["status"]);
    }

    [Fact]
    public async Task Fila_diferente_do_usb_vira_aviso_e_nao_problema()
    {
        var (world, connection) = Setup(driver: "EPSON TM-T20X Receipt");

        var (snapshot, analysis, _) = await Analyze(world, connection);

        Assert.True(snapshot.Identification!.Printers.Single().QueueDisagrees);
        var finding = snapshot.DeviceError.Findings.Single();
        Assert.Equal(Severity.Medium, finding.Severity);
        Assert.Equal(CheckVerdict.Healthy, snapshot.DeviceError.Verdict);
        Assert.Contains("1 com a fila diferente do USB", snapshot.DeviceError.Summary);
        Assert.DoesNotContain(analysis.Causes, c => c.Code == CauseCodes.DeviceError);
    }

    [Fact]
    public async Task Impressora_usb_conectada_sem_driver_e_problema_e_vira_causa_de_dispositivo()
    {
        var (world, connection) = Setup();
        connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([]);
        connection.ProblemDevices = SourceResult<UsbProblemDeviceInfo>.Ok(
            [new UsbProblemDeviceInfo("Dispositivo desconhecido", "03F0", "0001", 28, LooksLikePrinter: true)]);

        var (snapshot, analysis, _) = await Analyze(world, connection);

        Assert.Equal(CheckVerdict.Problem, snapshot.DeviceError.Verdict);
        Assert.Contains("sem driver", snapshot.DeviceError.Summary);
        Assert.Equal(28, snapshot.DeviceError.Facts!.Single().ErrorCode);
        var cause = Assert.Single(analysis.Causes, c => c.Code == CauseCodes.DeviceError);
        Assert.Contains("os drivers do dispositivo não estão instalados", cause.Description);
        Assert.Contains("VID_03F0&PID_0001", snapshot.DeviceError.Evidence.Last().Description);
        Assert.Contains(snapshot.DeviceError.Recommendations, r => r.Text.Contains("não instala drivers"));
    }

    [Fact]
    public async Task Usb_com_erro_que_nao_e_impressora_e_ignorado()
    {
        var (world, connection) = Setup();
        connection.ProblemDevices = SourceResult<UsbProblemDeviceInfo>.Ok(
            [new UsbProblemDeviceInfo("USB-SERIAL CH340", "067B", "2303", 10, LooksLikePrinter: false)]);

        var (snapshot, _, _) = await Analyze(world, connection);

        Assert.Equal(CheckVerdict.Healthy, snapshot.DeviceError.Verdict);
        Assert.Empty(snapshot.Identification!.ProblemDevices);
        Assert.DoesNotContain(snapshot.DeviceError.Evidence, e => e.Description.Contains("CH340"));
    }

    [Fact]
    public async Task Dispositivo_desconectado_aparece_como_fato_sem_virar_problema()
    {
        var (world, connection) = Setup();
        connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([Argox(present: false, error: 45)]);

        var (snapshot, _, events) = await Analyze(world, connection);

        Assert.Equal(IdentificationStatus.Disconnected, snapshot.Identification!.Printers.Single().Status);
        Assert.Equal(CheckVerdict.Healthy, snapshot.DeviceError.Verdict);
        Assert.Contains("não está conectado", events.Of<StepFinished>().Single(s => s.Key == "device").Detail!.ValueRead);
    }

    [Fact]
    public async Task Fonte_que_falhou_nao_vira_conclusao()
    {
        var (world, connection) = Setup();
        connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Fail(SourceStatus.Unavailable, "erro da SetupAPI");

        var (snapshot, _, _) = await Analyze(world, connection);

        Assert.Empty(snapshot.Identification!.Printers);
        Assert.Contains("não foi possível ler", snapshot.DeviceError.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(snapshot.DeviceError.Sources, s => s.Status == SourceStatus.Unavailable);
    }

    [Fact]
    public async Task Sem_impressora_usb_nada_e_acrescentado()
    {
        var world = new GuidedWorld();
        world.Printers(GuidedWorld.Pdf(isDefault: true));
        var (snapshot, _, events) = await Analyze(world, new FakePrinterConnectionProvider());

        Assert.Empty(events.Of<ConnectionChecked>());
        Assert.DoesNotContain("Nenhuma impressora USB", snapshot.DeviceError.Summary);
    }

    // ---- --demo ----

    private static async Task<UsbIdentificationFacts> RunDemo(string scenario)
    {
        var demo = DemoPrintingProvider.Create(scenario)!;
        var (snapshot, _) = await NotPrintingScenario.Create(demo, demo, demo)
            .AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None);
        return snapshot.Identification!;
    }

    [Fact]
    public async Task Demo_mostra_um_modelo_identificado_e_outro_nao()
    {
        var identified = (await RunDemo("usb-identificada")).Printers.Single();
        var notIdentified = (await RunDemo("usb-nao-identificada")).Printers.Single();

        Assert.Equal(IdentificationStatus.Identified, identified.Status);
        Assert.Equal("HP LaserJet Pro M404", identified.Model);
        Assert.Equal(IdentificationStatus.NotIdentified, notIdentified.Status);
    }

    [Theory]
    [InlineData("usb-fila-diferente", IdentificationStatus.Identified, true)]
    [InlineData("usb-serial", IdentificationStatus.SerialBridge, false)]
    public async Task Demo_cobre_fila_diferente_e_usb_serial(string scenario, IdentificationStatus status, bool disagrees)
    {
        var printer = (await RunDemo(scenario)).Printers.Single();

        Assert.Equal(status, printer.Status);
        Assert.Equal(disagrees, printer.QueueDisagrees);
    }

    [Fact]
    public async Task Demo_sem_driver_traz_o_dispositivo_com_erro_28()
    {
        var facts = await RunDemo("usb-sem-driver");

        var device = Assert.Single(facts.ProblemDevices);
        Assert.Equal(28, device.ErrorCode);
        Assert.True(device.LooksLikePrinter);
    }

    [Fact]
    public void Todos_os_cenarios_de_demonstracao_novos_existem()
    {
        foreach (var name in new[] { "usb-identificada", "usb-nao-identificada", "usb-fila-diferente", "usb-sem-driver", "usb-serial" })
            Assert.NotNull(DemoPrintingProvider.Create(name));
    }
}
