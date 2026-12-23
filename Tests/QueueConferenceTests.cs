using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;

namespace AutomationPlatform.Tests;

/// <summary>A porta do equipamento e a conferência da fila: regras puras, só dados nas entradas.</summary>
public class QueueConferenceTests
{
    private const string Driver = "Argox OS-214 plus series PPLA";
    private static readonly DriverModel Argox = DriverCatalog.Default.FindByAction(PrinterActionIds.InstallArgoxDriver)!;

    private static UsbPrintDeviceInfo ArgoxDevice(string port = "USB002", bool present = true) =>
        new(port, "Argox", present, null, null, present ? 0 : 45, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A");

    private static UsbPrintDeviceInfo OtherDevice(string port) =>
        new(port, "TSC", true, null, null, 0, [@"USBPRINT\TSCTTP-244CE3C8E"], [], "1203", "0230");

    private static SourceResult<UsbPrintDeviceInfo> Devices(params UsbPrintDeviceInfo[] items) => SourceResult<UsbPrintDeviceInfo>.Ok(items);

    private static PrinterStateInfo Queue(string name, string? port, string? driver = Driver) => new(name, port, false, 3, 2, false, driver);

    private static SourceResult<PrinterStateInfo> Queues(params PrinterStateInfo[] items) => SourceResult<PrinterStateInfo>.Ok(items);

    private static readonly DevicePort OnUsb002 = new(DevicePortStatus.Found, "USB002", "");

    // --- Porta do equipamento ---

    [Fact]
    public void Porta_do_equipamento_conectado_e_achada_pelo_que_ele_envia()
    {
        var port = UsbDevicePort.Locate(Devices(OtherDevice("USB001"), ArgoxDevice("USB002")), Argox);

        Assert.Equal(DevicePortStatus.Found, port.Status);
        Assert.Equal("USB002", port.Port);
    }

    [Fact]
    public void Equipamento_desconectado_ou_de_outro_modelo_nao_conta()
    {
        var port = UsbDevicePort.Locate(Devices(OtherDevice("USB001"), ArgoxDevice("USB003", present: false)), Argox);

        Assert.Equal(DevicePortStatus.NotConnected, port.Status);
        Assert.Null(port.Port);
    }

    [Fact]
    public void Dois_equipamentos_do_mesmo_modelo_nao_escolhe_nenhum()
    {
        var port = UsbDevicePort.Locate(Devices(ArgoxDevice("USB002"), ArgoxDevice("USB004")), Argox);

        Assert.Equal(DevicePortStatus.Ambiguous, port.Status);
        Assert.Null(port.Port);
        Assert.Contains("USB002, USB004", port.Detail);
    }

    [Fact]
    public void Leitura_dos_dispositivos_que_falha_e_nao_sei_nunca_desconectado()
    {
        var port = UsbDevicePort.Locate(SourceResult<UsbPrintDeviceInfo>.Fail(SourceStatus.Unavailable, "SetupAPI falhou"), Argox);

        Assert.Equal(DevicePortStatus.Unreadable, port.Status);
        Assert.Contains("SetupAPI falhou", port.Detail);
    }

    // --- Conferência ---

    [Fact]
    public void Uma_fila_na_porta_com_o_driver_do_catalogo_esta_pronta()
    {
        var result = QueueConference.Evaluate(Queues(Queue("Microsoft Print to PDF", "PORTPROMPT:"), Queue("Argox", "USB002")), OnUsb002, Driver);

        Assert.Equal(ConferenceOutcome.Ready, result.Outcome);
        Assert.Equal("Argox", result.Queue!.Name);
    }

    [Fact]
    public void Driver_compara_sem_diferenciar_maiusculas_nem_espacos_nas_pontas()
    {
        var result = QueueConference.Evaluate(Queues(Queue("Argox", " usb002 ", "argox os-214 PLUS series ppla ")), OnUsb002, Driver);

        Assert.Equal(ConferenceOutcome.Ready, result.Outcome);
    }

    [Fact]
    public void Nenhuma_fila_na_porta_e_nao_encontrada()
    {
        var result = QueueConference.Evaluate(Queues(Queue("Microsoft Print to PDF", "PORTPROMPT:"), Queue("TSC", "USB001", "TSC")), OnUsb002, Driver);

        Assert.Equal(ConferenceOutcome.NotFound, result.Outcome);
        Assert.Equal("USB002", result.Port);
        Assert.Empty(result.QueuesOnPort);
    }

    [Fact]
    public void Fila_na_porta_com_outro_driver_e_driver_diferente()
    {
        var result = QueueConference.Evaluate(Queues(Queue("Argox", "USB002", "Generic / Text Only")), OnUsb002, Driver);

        Assert.Equal(ConferenceOutcome.DifferentDriver, result.Outcome);
        Assert.Contains("Generic / Text Only", result.Detail);
    }

    [Fact]
    public void Fila_na_porta_sem_driver_informado_e_driver_diferente_nao_pronta()
    {
        var result = QueueConference.Evaluate(Queues(Queue("Argox", "USB002", null)), OnUsb002, Driver);

        Assert.Equal(ConferenceOutcome.DifferentDriver, result.Outcome);
    }

    [Fact]
    public void Duas_filas_na_mesma_porta_e_duplicada_mesmo_com_o_driver_certo()
    {
        var result = QueueConference.Evaluate(Queues(Queue("Argox", "USB002"), Queue("Argox (Cópia 1)", "USB002")), OnUsb002, Driver);

        Assert.Equal(ConferenceOutcome.Duplicated, result.Outcome);
        Assert.Equal(["Argox", "Argox (Cópia 1)"], result.QueuesOnPort);
        Assert.Null(result.Queue);
    }

    [Theory]
    [InlineData(SourceStatus.Unavailable)]
    [InlineData(SourceStatus.PermissionDenied)]
    [InlineData(SourceStatus.Failed)]
    public void Leitura_das_filas_que_falha_nunca_vira_nao_encontrada(SourceStatus status)
    {
        var result = QueueConference.Evaluate(SourceResult<PrinterStateInfo>.Fail(status, "WMI falhou"), OnUsb002, Driver);

        Assert.Equal(ConferenceOutcome.Unreadable, result.Outcome);
        Assert.Contains("WMI falhou", result.Detail);
    }

    [Theory]
    [InlineData(DevicePortStatus.NotConnected)]
    [InlineData(DevicePortStatus.Ambiguous)]
    [InlineData(DevicePortStatus.Unreadable)]
    public void Porta_desconhecida_nunca_vira_nao_encontrada_mesmo_sem_fila_nenhuma(DevicePortStatus status)
    {
        var result = QueueConference.Evaluate(Queues(), new DevicePort(status, null, "motivo"), Driver);

        Assert.Equal(ConferenceOutcome.Unreadable, result.Outcome);
        Assert.Null(result.Port);
    }
}
