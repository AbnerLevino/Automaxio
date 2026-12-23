using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Identification;

namespace AutomationPlatform.Tests;

/// <summary>As regras de identificação do modelo da impressora USB (sem Windows: só dados nas entradas).</summary>
public class UsbPrinterIdentifierTests
{
    // O que o ensaio mostrou na Argox: o Windows corta o texto em 20 caracteres e acrescenta 4 dígitos de verificação.
    private const string ArgoxHardwareId = @"USBPRINT\ARGOX_OS-214_plus_PP8D5D";
    private static readonly UsbIdentityTable EmptyTable = UsbIdentityTable.Parse("""{ "version": 1, "devices": [] }""");
    private static readonly UsbIdentityTable OneEntry = UsbIdentityTable.Parse("""
        { "version": 1, "devices": [
          { "vid": "1664", "pid": "019A", "manufacturer": "Argox", "model": "OS-214 plus", "catalogId": "argox-os-214", "evidence": "teste" }
        ] }
        """);

    private static PrinterStateInfo Queue(string name = "Argox OS-214 plus series PPLA", string? port = "USB002", string? driver = "Argox OS-214 plus series PPLA") =>
        new(name, port, false, 3, 2, true, driver);

    private static UsbPrintDeviceInfo Device(
        string port = "USB002", bool present = true, int? error = 0, string[]? hardwareIds = null, string? vid = "1664", string? pid = "019A") =>
        new(port, "dispositivo", present, null, null, error, hardwareIds ?? [ArgoxHardwareId], [], vid, pid);

    // ---- Fonte 1: o ID que a própria impressora envia ----

    [Fact]
    public void Fonte_1_usa_o_id_da_impressora_e_diz_de_onde_veio()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(), [Device()], EmptyTable)!;

        Assert.Equal(IdentificationStatus.Identified, result.Status);
        Assert.Equal(IdentificationSource.Ieee1284, result.Source);
        Assert.Equal("ARGOX OS-214 plus PP", result.Model);
        Assert.Contains("IEEE 1284", result.Describe());
    }

    [Fact]
    public void Fonte_1_avisa_que_o_texto_pode_estar_cortado_quando_tem_20_caracteres()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(), [Device()], EmptyTable)!;

        Assert.True(result.TextMayBeCut);
        Assert.Contains("incompleto", result.Describe());
    }

    [Fact]
    public void Fonte_1_tem_prioridade_sobre_a_tabela_de_vid_pid()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(), [Device()], OneEntry)!;

        Assert.Equal(IdentificationSource.Ieee1284, result.Source);
    }

    // ---- Fonte 2: VID/PID pela tabela ----

    [Fact]
    public void Fonte_2_usa_a_tabela_quando_a_impressora_nao_envia_o_id()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(), [Device(hardwareIds: [])], OneEntry)!;

        Assert.Equal(IdentificationSource.UsbVidPid, result.Source);
        Assert.Equal("Argox", result.Manufacturer);
        Assert.Equal("OS-214 plus", result.Model);
        Assert.Equal("argox-os-214", result.CatalogId);
        Assert.Contains("tabela", result.Describe());
    }

    [Fact]
    public void Tabela_vazia_nao_identifica_nada_pelo_vid_pid()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(driver: null), [Device(hardwareIds: [])], EmptyTable)!;

        Assert.Equal(IdentificationStatus.NotIdentified, result.Status);
    }

    // ---- Fonte 3: o driver da fila ----

    [Fact]
    public void Fonte_3_usa_o_driver_da_fila_e_diz_que_nao_confirmou_pelo_usb()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(), [Device(hardwareIds: [], vid: null, pid: null)], EmptyTable)!;

        Assert.Equal(IdentificationSource.QueueDriver, result.Source);
        Assert.Equal("Argox OS-214 plus series PPLA", result.Model);
        Assert.Contains("Não consegui identificar o modelo pelo USB", result.Describe());
        Assert.False(result.QueueDisagrees);
    }

    // ---- Nada bateu ----

    [Theory]
    [InlineData("HP Universal Printing PCL 6")]
    [InlineData("Generic / Text Only")]
    [InlineData("Microsoft IPP Class Driver")]
    [InlineData(null)]
    public void Driver_generico_ou_ausente_nao_vira_modelo_e_nada_bate_diz_que_nao_conseguiu(string? driver)
    {
        var result = UsbPrinterIdentifier.Identify(Queue(driver: driver), [Device(hardwareIds: [], vid: "FFFF", pid: "FFFF")], EmptyTable)!;

        Assert.Equal(IdentificationStatus.NotIdentified, result.Status);
        Assert.Null(result.Source);
        Assert.Equal("'Argox OS-214 plus series PPLA' (porta USB002): não consegui identificar o modelo pelo USB.", result.Describe());
    }

    // ---- Conversor USB-serial ----

    [Theory]
    [InlineData("COM3")]
    [InlineData("com4:")]
    public void Porta_serial_nunca_vira_modelo_mesmo_que_haja_um_usb_com_vid_pid_conhecido(string port)
    {
        var result = UsbPrinterIdentifier.Identify(Queue(port: port), [Device(port: "USB002")], OneEntry)!;

        Assert.Equal(IdentificationStatus.SerialBridge, result.Status);
        Assert.Null(result.Model);
        Assert.Null(result.Source);
        Assert.Contains("chip", result.Describe());
    }

    // ---- Ligação fila → dispositivo ----

    [Fact]
    public void Liga_pela_porta_e_nao_pelo_nome()
    {
        var other = Device(port: "USB001", hardwareIds: [@"USBPRINT\EPSON_TM-T20X0000"]);
        var result = UsbPrinterIdentifier.Identify(Queue(port: "USB002"), [other, Device(port: "USB002")], EmptyTable)!;

        Assert.StartsWith("ARGOX", result.Model);
    }

    [Fact]
    public void Dispositivo_conhecido_mas_desconectado_nao_e_identificado()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(), [Device(present: false, error: 45)], EmptyTable)!;

        Assert.Equal(IdentificationStatus.Disconnected, result.Status);
        Assert.Null(result.Model);
        Assert.Contains("não está conectado", result.Describe());
        Assert.Contains("45", result.Describe());
    }

    [Fact]
    public void Sem_dispositivo_na_porta_diz_que_nao_conseguiu_ligar_em_vez_de_chutar()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(port: "USB009"), [Device(port: "USB002")], OneEntry)!;

        Assert.Equal(IdentificationStatus.NotLinked, result.Status);
        Assert.Null(result.Model);
    }

    [Fact]
    public void Dois_dispositivos_presentes_na_mesma_porta_nao_sao_escolhidos()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(), [Device(), Device(hardwareIds: [@"USBPRINT\OUTRA_COISA1234"])], EmptyTable)!;

        Assert.Equal(IdentificationStatus.Ambiguous, result.Status);
        Assert.Null(result.Model);
    }

    [Fact]
    public void Um_presente_e_um_antigo_na_mesma_porta_usa_o_presente()
    {
        var old = Device(present: false, error: 45, hardwareIds: [@"USBPRINT\OUTRA_COISA1234"]);

        var result = UsbPrinterIdentifier.Identify(Queue(), [old, Device()], EmptyTable)!;

        Assert.Equal(IdentificationStatus.Identified, result.Status);
        Assert.StartsWith("ARGOX", result.Model);
    }

    [Theory]
    [InlineData("PORTPROMPT:")]
    [InlineData("IP_192.168.0.50")]
    [InlineData("WSD-1234")]
    [InlineData("LPT1:")]
    [InlineData(null)]
    public void Filas_virtuais_de_rede_ou_sem_porta_ficam_fora(string? port) =>
        Assert.Null(UsbPrinterIdentifier.Identify(Queue(port: port), [Device()], OneEntry));

    // ---- Fila diferente do USB ----

    [Fact]
    public void Avisa_quando_a_fila_usa_o_driver_de_outro_modelo()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(driver: "EPSON TM-T20X Receipt"), [Device()], EmptyTable)!;

        Assert.True(result.QueueDisagrees);
        Assert.Contains("ATENÇÃO", result.Describe());
        Assert.Contains("EPSON TM-T20X Receipt", result.Describe());
    }

    [Fact]
    public void Nao_avisa_quando_o_driver_e_do_mesmo_modelo_mesmo_com_o_texto_do_usb_cortado()
    {
        // "ARGOX OS-214 plus PP" (cortado) x "Argox OS-214 plus series PPLA": "PP" é o começo de "PPLA".
        var result = UsbPrinterIdentifier.Identify(Queue(driver: "Argox OS-214 plus series PPLA"), [Device()], EmptyTable)!;

        Assert.False(result.QueueDisagrees);
    }

    [Fact]
    public void Nao_avisa_com_driver_generico_porque_ele_nao_diz_qual_e_o_modelo()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(driver: "HP Universal Printing PCL 6"), [Device()], EmptyTable)!;

        Assert.False(result.QueueDisagrees);
    }

    [Fact]
    public void Avisa_tambem_quando_a_identificacao_veio_da_tabela()
    {
        var result = UsbPrinterIdentifier.Identify(Queue(driver: "EPSON TM-T20X Receipt"), [Device(hardwareIds: [])], OneEntry)!;

        Assert.Equal(IdentificationSource.UsbVidPid, result.Source);
        Assert.True(result.QueueDisagrees);
    }

    // ---- O ID de hardware ----

    [Theory]
    [InlineData(@"USBPRINT\ARGOX_OS-214_plus_PP8D5D", "ARGOX OS-214 plus PP", true)]
    [InlineData(@"usbprint\EPSON_L31509C3F", "EPSON L3150", false)]
    public void Le_o_texto_do_id_tirando_o_prefixo_e_a_verificacao(string id, string text, bool cut)
    {
        var read = Ieee1284Id.TryRead([id])!.Value;

        Assert.Equal(text, read.Value);
        Assert.Equal(cut, read.MayBeCut);
    }

    [Theory]
    [InlineData(@"USB\VID_1664&PID_019A")]   // não é USBPRINT
    [InlineData(@"USBPRINT\")]
    public void Id_que_nao_e_de_impressao_ou_vazio_nao_identifica(string id) =>
        Assert.Null(Ieee1284Id.TryRead([id]));

    [Fact]
    public void Sem_ids_nao_identifica() => Assert.Null(Ieee1284Id.TryRead(null));

    // ---- Órfãos: dispositivo USB presente, SEM fila nenhuma (o caso real do ensaio com a Argox) ----

    [Fact]
    public void Dispositivo_sem_fila_correspondente_e_orfao_e_identificado_pelo_ieee1284()
    {
        var orphans = UsbPrinterIdentifier.IdentifyOrphans([], [Device()], EmptyTable);

        var orphan = Assert.Single(orphans);
        Assert.True(orphan.Identified);
        Assert.Equal(IdentificationSource.Ieee1284, orphan.Source);
        Assert.Equal("ARGOX OS-214 plus PP", orphan.Model);
        Assert.Equal("USB002", orphan.PortName);
        Assert.Contains("sem fila instalada", orphan.Describe());
    }

    [Fact]
    public void Dispositivo_sem_ieee1284_usa_a_tabela_de_vid_pid()
    {
        var orphans = UsbPrinterIdentifier.IdentifyOrphans([], [Device(hardwareIds: [])], OneEntry);

        var orphan = Assert.Single(orphans);
        Assert.True(orphan.Identified);
        Assert.Equal(IdentificationSource.UsbVidPid, orphan.Source);
        Assert.Equal("Argox", orphan.Manufacturer);
        Assert.Equal("OS-214 plus", orphan.Model);
        Assert.Equal("argox-os-214", orphan.CatalogId);
    }

    [Fact]
    public void Dispositivo_sem_ieee1284_e_sem_tabela_e_orfao_nao_identificado()
    {
        var orphans = UsbPrinterIdentifier.IdentifyOrphans([], [Device(hardwareIds: [], vid: "FFFF", pid: "FFFF")], EmptyTable);

        var orphan = Assert.Single(orphans);
        Assert.False(orphan.Identified);
        Assert.Null(orphan.Model);
        Assert.Contains("não consegui identificar o modelo", orphan.Describe());
    }

    [Fact]
    public void Dispositivo_com_fila_na_mesma_porta_nao_e_orfao()
    {
        var orphans = UsbPrinterIdentifier.IdentifyOrphans([Queue()], [Device()], EmptyTable);

        Assert.Empty(orphans);
    }

    [Fact]
    public void Dispositivo_desconectado_nao_e_orfao()
    {
        var orphans = UsbPrinterIdentifier.IdentifyOrphans([], [Device(present: false, error: 45)], EmptyTable);

        Assert.Empty(orphans);
    }

    [Fact]
    public void Fila_em_outra_porta_nao_impede_o_orfao_de_aparecer()
    {
        var orphans = UsbPrinterIdentifier.IdentifyOrphans([Queue(port: "USB001")], [Device(port: "USB002")], EmptyTable);

        var orphan = Assert.Single(orphans);
        Assert.Equal("USB002", orphan.PortName);
    }
}
