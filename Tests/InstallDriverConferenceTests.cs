using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;

namespace AutomationPlatform.Tests;

/// <summary>A instalação sobre a conferência: os casos que a regra antiga (só pelos "órfãos") não separava.</summary>
public class InstallDriverConferenceTests
{
    private const string QueueDriver = "Argox OS-214 plus series PPLA";
    private static readonly DriverModel Argox = DriverCatalog.Default.FindByAction(PrinterActionIds.InstallArgoxDriver)!;

    private static UsbPrintDeviceInfo ArgoxDevice(string port) =>
        new(port, "Argox", true, null, null, 0, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A");

    private static (GuidedWorld World, InstallDriverAction Action) Setup(params UsbPrintDeviceInfo[] devices)
    {
        var world = new GuidedWorld();
        world.Printers();
        var connection = new FakePrinterConnectionProvider { UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok(devices) };
        return (world, new InstallDriverAction(Argox, world.Sys, connection, new NoExecutor()));
    }

    private sealed class NoExecutor : IElevatedExecutor
    {
        public Task<ExecutionResult> RunAsync(string actionId, ActionTarget target, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("não deveria executar");
    }

    [Fact]
    public async Task Duas_argox_conectadas_nao_instala_porque_nao_sabe_qual()
    {
        var (_, action) = Setup(ArgoxDevice("USB002"), ArgoxDevice("USB004"));

        var result = await action.CheckPreconditionAsync(new ActionTarget(), default);

        Assert.False(result.Met);
        Assert.Contains("não escolho", result.Reason);
    }

    [Fact]
    public async Task Fila_com_outro_driver_na_porta_da_argox_nao_instala_por_cima()
    {
        var (world, action) = Setup(ArgoxDevice("USB002"));
        world.Printers(new PrinterStateInfo("Etiquetas", "USB002", false, 3, 2, true, "Generic / Text Only"));

        var result = await action.CheckPreconditionAsync(new ActionTarget(), default);

        Assert.False(result.Met);
        Assert.Contains("Generic / Text Only", result.Reason);
    }

    [Fact]
    public async Task Leitura_das_filas_que_falha_nao_vira_pre_condicao_ok()
    {
        var (world, action) = Setup(ArgoxDevice("USB002"));
        world.Sys.PrinterStates = SourceResult<PrinterStateInfo>.Fail(SourceStatus.Failed, "WMI falhou");

        var result = await action.CheckPreconditionAsync(new ActionTarget(), default);

        Assert.False(result.Met);
        Assert.Contains("WMI falhou", result.Reason);
    }

    [Fact]
    public async Task Duas_filas_na_porta_depois_de_instalar_nao_confirma()
    {
        var (world, action) = Setup(ArgoxDevice("USB002"));
        world.Printers(
            new PrinterStateInfo("Argox OS-214 plus series PPLA", "USB002", false, 3, 2, true, QueueDriver),
            new PrinterStateInfo("Argox OS-214 plus series PPLA (Cópia 1)", "USB002", false, 3, 2, false, QueueDriver));

        var result = await action.VerifyAsync(new ActionTarget(), default);

        Assert.Equal(VerificationOutcome.Inconclusive, result.Outcome);
        Assert.Contains("2 filas", result.Detail);
    }

    [Fact]
    public async Task Fila_de_outra_porta_nao_conta_como_a_fila_da_argox()
    {
        var (world, action) = Setup(ArgoxDevice("USB002"));
        world.Printers(new PrinterStateInfo("Argox OS-214 plus series PPLA", "USB001", false, 3, 2, true, QueueDriver));

        var result = await action.VerifyAsync(new ActionTarget(), default);

        Assert.Equal(VerificationOutcome.NotResolved, result.Outcome);
        Assert.Contains("USB002", result.Detail);
    }
}
