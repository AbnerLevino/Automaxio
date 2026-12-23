using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Diagnostics.Printing.Identification;

namespace AutomationPlatform.Tests;

public class DriverCatalogTests
{
    private const string ArgoxIeee = "ARGOX OS-214 plus PP";   // como o Windows grava: cortado em 20 caracteres

    private static string Json(string package = """
        { "actionId": "printing.driver.install.x", "folder": "x", "inf": "x.inf", "catalog": "x.cat", "signer": "S",
          "provider": "P", "version": "1.0", "queueDriver": "X", "evidence": "visto" }
        """, string id = "x-1", string prefixes = """["MARCA X-1"]""") =>
        $$"""
        { "version": 1, "models": [
          { "id": "{{id}}", "manufacturer": "Marca", "model": "X-1", "ieee1284Prefixes": {{prefixes}}, "evidence": "visto",
            "package": {{package}} } ] }
        """;

    [Fact]
    public void O_catalogo_embutido_tem_so_a_argox_com_os_dados_reais_do_pacote()
    {
        var model = Assert.Single(DriverCatalog.Default.Models);

        Assert.Equal("argox-os-214-plus", model.Id);
        var package = Assert.IsType<DriverPackage>(model.Package);
        Assert.Equal(PrinterActionIds.InstallArgoxDriver, package.ActionId);
        Assert.Equal("argox.inf", package.Inf);
        Assert.Equal("Argox.cat", package.Catalog);
        Assert.Equal("Seagull Software, LLC", package.Signer);
        Assert.Equal("Argox OS-214 plus series PPLA", package.QueueDriver);
        Assert.False(string.IsNullOrWhiteSpace(package.Evidence));
    }

    [Theory]
    [InlineData(ArgoxIeee, null, true)]                         // o texto real do ensaio, cortado
    [InlineData("argox_os214 PLUS", null, true)]                // só letras e números contam
    [InlineData(null, "argox-os-214-plus", true)]               // pelo catalogId da tabela VID/PID
    [InlineData("ARGOX OS-214 TT", null, false)]                // outro modelo da mesma marca
    [InlineData("EPSON TM-T20X", null, false)]
    [InlineData(null, null, false)]
    public void Reconhece_a_argox_pelo_texto_ieee_1284_ou_pelo_catalog_id(string? text, string? catalogId, bool expected)
    {
        Assert.Equal(expected, DriverCatalog.Default.Match(text, catalogId) is not null);
    }

    [Fact]
    public void Equipamento_nao_identificado_nunca_casa_com_um_pacote()
    {
        var orphan = new OrphanUsbDevice("USB002", Identified: false, UsbVid: "1664", UsbPid: "019A");

        Assert.Null(DriverCatalog.Default.Match(orphan));
    }

    [Fact]
    public void Fila_identificada_so_pelo_nome_do_driver_nao_conta_como_equipamento_identificado()
    {
        var byDriver = new PrinterIdentification("Argox", "USB002", IdentificationStatus.Identified,
            IdentificationSource.QueueDriver, Model: "Argox OS-214 plus series PPLA");

        Assert.Null(DriverCatalog.Default.Match(byDriver));
    }

    [Fact]
    public void Busca_por_id_e_por_acao()
    {
        Assert.NotNull(DriverCatalog.Default.Find("ARGOX-OS-214-PLUS"));
        Assert.Null(DriverCatalog.Default.Find("zebra-gc420t"));
        Assert.Equal("argox-os-214-plus", DriverCatalog.Default.FindByAction(PrinterActionIds.InstallArgoxDriver)?.Id);
        Assert.Null(DriverCatalog.Default.FindByAction(PrinterActionIds.RestartSpooler));
    }

    [Fact]
    public void Um_json_valido_carrega()
    {
        var model = Assert.Single(DriverCatalog.Parse(Json()).Models);

        Assert.Equal(@"x\x.inf", model.Package!.RelativeInfPath);
    }

    [Theory]
    [InlineData("""{ "actionId": "a", "folder": "..\\..\\Windows", "inf": "x.inf", "catalog": "x.cat", "signer": "S", "provider": "P", "version": "1", "queueDriver": "X", "evidence": "e" }""")]
    [InlineData("""{ "actionId": "a", "folder": "C:\\temp", "inf": "x.inf", "catalog": "x.cat", "signer": "S", "provider": "P", "version": "1", "queueDriver": "X", "evidence": "e" }""")]
    [InlineData("""{ "actionId": "a", "folder": "x", "inf": "sub\\x.inf", "catalog": "x.cat", "signer": "S", "provider": "P", "version": "1", "queueDriver": "X", "evidence": "e" }""")]
    [InlineData("""{ "actionId": "a", "folder": "x", "inf": "x.exe", "catalog": "x.cat", "signer": "S", "provider": "P", "version": "1", "queueDriver": "X", "evidence": "e" }""")]
    [InlineData("""{ "actionId": "a", "folder": "x", "inf": "x.inf", "catalog": "x.dll", "signer": "S", "provider": "P", "version": "1", "queueDriver": "X", "evidence": "e" }""")]
    [InlineData("""{ "actionId": "a", "folder": "x", "inf": "x.inf", "catalog": "x.cat", "signer": "", "provider": "P", "version": "1", "queueDriver": "X", "evidence": "e" }""")]
    [InlineData("""{ "actionId": "a", "folder": "x", "inf": "x.inf", "catalog": "x.cat", "signer": "S", "provider": "P", "version": "1", "queueDriver": "X" }""")]
    public void Pacote_com_caminho_perigoso_ou_campo_faltando_falha_ao_carregar(string package)
    {
        Assert.Throws<InvalidDataException>(() => DriverCatalog.Parse(Json(package)));
    }

    [Theory]
    [InlineData("Argox OS 214")]     // maiúscula
    [InlineData("argox_os")]         // sublinhado
    [InlineData("")]
    public void Id_de_modelo_invalido_falha_ao_carregar(string id)
    {
        Assert.Throws<InvalidDataException>(() => DriverCatalog.Parse(Json(id: id)));
    }

    [Fact]
    public void Prefixo_curto_demais_falha_ao_carregar()
    {
        Assert.Throws<InvalidDataException>(() => DriverCatalog.Parse(Json(prefixes: """["X-1"]""")));
    }

    [Fact]
    public void Dois_pacotes_com_a_mesma_acao_falham_ao_carregar()
    {
        const string json = """
            { "version": 1, "models": [
              { "id": "a", "manufacturer": "M", "model": "A", "evidence": "e",
                "package": { "actionId": "printing.driver.install.x", "folder": "a", "inf": "a.inf", "catalog": "a.cat", "signer": "S", "provider": "P", "version": "1", "queueDriver": "A", "evidence": "e" } },
              { "id": "b", "manufacturer": "M", "model": "B", "evidence": "e",
                "package": { "actionId": "printing.driver.install.x", "folder": "b", "inf": "b.inf", "catalog": "b.cat", "signer": "S", "provider": "P", "version": "1", "queueDriver": "B", "evidence": "e" } } ] }
            """;

        Assert.Throws<InvalidDataException>(() => DriverCatalog.Parse(json));
    }

    // ---- Ligação com o CauseAnalyzer ----

    private static async Task<PrintingSnapshot> SnapshotWithArgoxWithoutQueue()
    {
        var world = new GuidedWorld();
        world.Printers();
        var connection = new FakePrinterConnectionProvider
        {
            UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok(
                [new UsbPrintDeviceInfo("USB002", "Argox", true, null, null, 0, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A")])
        };
        var (snapshot, _) = await NotPrintingScenario.Create(world.Sys, world.Dev, connection)
            .AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None, new EventLog());
        return snapshot;
    }

    [Fact]
    public async Task Modelo_cadastrado_sem_pacote_vira_causa_sem_acao_candidata()
    {
        var snapshot = await SnapshotWithArgoxWithoutQueue();
        var withoutPackage = DriverCatalog.Parse("""
            { "version": 1, "models": [ { "id": "argox-os-214-plus", "manufacturer": "Argox", "model": "OS-214 plus",
              "ieee1284Prefixes": ["ARGOX OS-214 plus"], "evidence": "e" } ] }
            """);

        var analysis = CauseAnalyzer.Analyze(snapshot, TargetMode.DefaultOrPhysical, drivers: withoutPackage);

        var cause = Assert.Single(analysis.Causes, c => c.Code == CauseCodes.ImpressoraNaoInstalada);
        Assert.Null(cause.CandidateActionId);
    }

    [Fact]
    public async Task A_acao_candidata_vem_do_pacote_do_catalogo_e_nao_de_um_nome_fixo()
    {
        var snapshot = await SnapshotWithArgoxWithoutQueue();
        var other = DriverCatalog.Parse(Json(prefixes: """["ARGOX OS-214 plus"]"""));

        var analysis = CauseAnalyzer.Analyze(snapshot, TargetMode.DefaultOrPhysical, drivers: other);

        Assert.Equal("printing.driver.install.x",
            Assert.Single(analysis.Causes, c => c.Code == CauseCodes.ImpressoraNaoInstalada).CandidateActionId);
    }
}
