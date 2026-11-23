using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Platform.Windows;

namespace AutomationPlatform.Tests;

public class DriverCheckTests
{
    private static FakePrintSystemProvider System(params PrinterStateInfo[] printers) => new()
    {
        PrinterStates = SourceResult<PrinterStateInfo>.Ok(printers)
    };

    private static PrinterStateInfo Queue(string name, string? driver, string port = "USB001") => new(name, port, false, 3, 2, false, driver);

    private static Task<CheckResult<IReadOnlyList<PrinterDriverFacts>>> RunAsync(FakePrintSystemProvider system) =>
        new DriverCheck(system).RunAsync(new NullDiagnosticProgress(), CancellationToken.None);

    [Fact]
    public async Task Le_nome_versao_e_fabricante_do_driver_de_cada_fila()
    {
        var system = System(Queue("Elgin I9", "ELGIN i9(USB)"), Queue("Microsoft Print to PDF", "Microsoft Print To PDF", "PORTPROMPT:"));
        system.Drivers = SourceResult<PrinterDriverInfo>.Ok([
            new("ELGIN i9(USB)", "Elgin", "1.7.0.0", "Windows x64"),
            new("Microsoft Print To PDF", "Microsoft", "10.0.26100.4484", "Windows x64")
        ]);

        var result = await RunAsync(system);

        Assert.Equal(CheckVerdict.Healthy, result.Verdict);
        var elgin = result.Facts!.Single(f => f.PrinterName == "Elgin I9");
        Assert.Equal(("ELGIN i9(USB)", "1.7.0.0", "Elgin", false), (elgin.DriverName, elgin.DriverVersion, elgin.Manufacturer, elgin.IsVirtual));
        Assert.True(result.Facts!.Single(f => f.PrinterName == "Microsoft Print to PDF").IsVirtual);
        // Evidência só das físicas: a fila virtual não é um equipamento.
        Assert.Contains("versão 1.7.0.0", Assert.Single(result.Evidence).Description);
    }

    [Fact]
    public async Task Com_o_mesmo_driver_para_x86_e_x64_vale_o_de_64_bits()
    {
        var system = System(Queue("Zebra ZD220", "ZDesigner ZD220-203dpi ZPL"));
        system.Drivers = SourceResult<PrinterDriverInfo>.Ok([
            new("ZDesigner ZD220-203dpi ZPL", "Zebra", "5.1.0.0", "Windows NT x86"),
            new("ZDesigner ZD220-203dpi ZPL", "Zebra", "5.1.7.0", "Windows x64")
        ]);

        var result = await RunAsync(system);

        Assert.Equal("5.1.7.0", Assert.Single(result.Facts!).DriverVersion);
    }

    [Fact]
    public async Task Sem_acesso_aos_pacotes_o_nome_vem_da_fila_e_a_versao_fica_em_branco_sem_inventar()
    {
        var system = System(Queue("Elgin I9", "ELGIN i9(USB)"));
        system.Drivers = SourceResult<PrinterDriverInfo>.Fail(SourceStatus.PermissionDenied, "acesso negado");

        var result = await RunAsync(system);

        var fact = Assert.Single(result.Facts!);
        Assert.Equal("ELGIN i9(USB)", fact.DriverName);
        Assert.Null(fact.DriverVersion);
        Assert.Contains(result.Limitations, l => l.Contains("versões ficaram em branco"));
    }

    [Fact]
    public async Task Sem_acesso_as_filas_nao_avalia()
    {
        var system = new FakePrintSystemProvider { PrinterStates = SourceResult<PrinterStateInfo>.Fail(SourceStatus.Unavailable, "WMI fora") };

        var result = await RunAsync(system);

        Assert.Equal(CheckVerdict.NotEvaluable, result.Verdict);
        Assert.Null(result.Facts);
    }

    [Fact]
    public async Task Nunca_aponta_problema_quem_julga_a_versao_e_o_painel()
    {
        var system = System(Queue("Qualquer", null));

        var result = await RunAsync(system);

        Assert.Equal(CheckVerdict.Healthy, result.Verdict);
        Assert.Empty(result.Findings);
        Assert.Contains("não informou o driver", Assert.Single(result.Evidence).Description);
    }

    [Theory]
    [InlineData(2814751477600644UL, "10.0.26100.4484")]   // o driver do PDF desta máquina, conferido contra o DriverVer do .inf
    [InlineData(281479271743489UL, "1.1.1.1")]
    [InlineData(0UL, null)]
    public void Versao_do_pacote_e_quatro_partes_de_16_bits(ulong packed, string? expected) =>
        Assert.Equal(expected, WmiPrintSystemProvider.DriverVersionText(packed));

    [Fact]
    public async Task O_fluxo_guiado_registra_o_driver_de_cada_fisica_na_linha_do_tempo()
    {
        var world = new GuidedWorld();
        world.Printers(GuidedWorld.Usb("Impressora X", isDefault: true) with { DriverName = "EPSON TM-T20X Receipt" });
        world.Sys.Drivers = SourceResult<PrinterDriverInfo>.Ok([new("EPSON TM-T20X Receipt", "EPSON", "6.0.2.0", "Windows x64")]);
        var flow = new GuidedNotPrintingFlow(world.Scenario(), new Engine.ActionCatalog([]), new Engine.RemediationPipeline(new Engine.InMemoryAuditLog()), new FakeUserInteraction());

        var report = await flow.RunAsync(new EventLog());

        var driver = report.Timeline.Last(e => e.Kind == TimelineKind.DriverFound);
        Assert.Equal("Impressora X", driver.Data!["printer"]);
        Assert.Equal("EPSON TM-T20X Receipt", driver.Data["driver"]);
        Assert.Equal("6.0.2.0", driver.Data["version"]);
        Assert.Equal("EPSON", driver.Data["manufacturer"]);
    }
}
