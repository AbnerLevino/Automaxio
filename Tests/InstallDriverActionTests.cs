using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Engine;

namespace AutomationPlatform.Tests;

public class InstallDriverActionTests
{
    private const string QueueDriver = "Argox OS-214 plus series PPLA";
    private static readonly DriverModel Argox = DriverCatalog.Default.FindByAction(PrinterActionIds.InstallArgoxDriver)!;

    private static UsbPrintDeviceInfo ArgoxDevice(string port = "USB002") =>
        new(port, "Argox", true, null, null, 0, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A");

    /// <summary>Executor elevado falso: anota o pedido e, se "funcionar", cria a fila no computador falso (como o pnputil + PnP).</summary>
    private sealed class FakeExecutor(GuidedWorld world, string? createsQueueWithDriver = QueueDriver) : IElevatedExecutor
    {
        public List<(string ActionId, ActionTarget Target)> Requests { get; } = [];
        public ExecutionResult Result { get; set; } = new(ExecutionOutcome.Done);

        public Task<ExecutionResult> RunAsync(string actionId, ActionTarget target, CancellationToken cancellationToken)
        {
            Requests.Add((actionId, target));
            if (Result.Outcome == ExecutionOutcome.Done && createsQueueWithDriver is not null)
                world.Printers(new PrinterStateInfo("Argox OS-214 plus series PPLA", "USB002", false, 3, 2, true, createsQueueWithDriver));
            return Task.FromResult(Result);
        }
    }

    private static (GuidedWorld World, FakePrinterConnectionProvider Connection, FakeExecutor Executor, InstallDriverAction Action) Setup(
        string? createsQueueWithDriver = QueueDriver)
    {
        var world = new GuidedWorld();
        world.Printers();   // máquina zerada: só a Argox conectada, sem fila nenhuma
        var connection = new FakePrinterConnectionProvider { UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([ArgoxDevice()]) };
        var executor = new FakeExecutor(world, createsQueueWithDriver);
        return (world, connection, executor, new InstallDriverAction(Argox, world.Sys, connection, executor));
    }

    [Fact]
    public void Id_nivel_e_confirmacao_vem_do_pacote_do_catalogo()
    {
        var (_, _, _, action) = Setup();

        Assert.Equal(PrinterActionIds.InstallArgoxDriver, action.Id);
        Assert.Equal(ActionLevel.N2, action.Level);
        var text = action.DescribeForConfirmation(new ActionTarget());
        Assert.Contains("Argox OS-214 plus", text);
        Assert.Contains("Seagull", text);
        Assert.Contains("2024.3.0.0", text);
        Assert.Contains("administrador", text);
    }

    [Fact]
    public void Modelo_sem_pacote_nao_vira_acao()
    {
        var world = new GuidedWorld();
        var withoutPackage = Argox with { Package = null };

        Assert.Throws<ArgumentException>(() =>
            new InstallDriverAction(withoutPackage, world.Sys, new FakePrinterConnectionProvider(), new FakeExecutor(world)));
    }

    [Fact]
    public async Task Pre_condicao_ok_com_a_argox_conectada_sem_fila()
    {
        var (_, _, _, action) = Setup();

        Assert.True((await action.CheckPreconditionAsync(new ActionTarget(), default)).Met);
    }

    [Fact]
    public async Task Pre_condicao_falha_quando_a_argox_ja_tem_fila()
    {
        var (world, _, _, action) = Setup();
        world.Printers(new PrinterStateInfo("Argox", "USB002", false, 3, 2, true, QueueDriver));

        var result = await action.CheckPreconditionAsync(new ActionTarget(), default);

        Assert.False(result.Met);
        Assert.Contains("já tem fila", result.Reason);
    }

    [Fact]
    public async Task Pre_condicao_falha_quando_o_orfao_e_outro_modelo()
    {
        var (_, connection, _, action) = Setup();
        connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok(
            [new UsbPrintDeviceInfo("USB003", "Epson", true, null, null, 0, [@"USBPRINT\EPSON_TM-T20X0000"], [], "04B8", "0202")]);

        var result = await action.CheckPreconditionAsync(new ActionTarget(), default);

        Assert.False(result.Met);
        Assert.Contains("não encontrei", result.Reason);
    }

    [Fact]
    public async Task Leitura_que_falha_nao_vira_pre_condicao_ok()
    {
        var (_, connection, _, action) = Setup();
        connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Fail(SourceStatus.PermissionDenied, "negado");

        Assert.False((await action.CheckPreconditionAsync(new ActionTarget(), default)).Met);
    }

    [Fact]
    public async Task Execucao_so_pede_ao_executor_elevado_pelo_id_da_lista_fixa()
    {
        var (_, _, executor, action) = Setup();

        await action.ExecuteAsync(new ActionTarget(), default);

        var request = Assert.Single(executor.Requests);
        Assert.Equal(PrinterActionIds.InstallArgoxDriver, request.ActionId);
        Assert.Null(request.Target.PrinterName);   // nada de caminho nem nome vindo da tela
    }

    [Fact]
    public async Task Verificacao_resolve_so_com_fila_na_mesma_porta_e_com_o_driver_do_pacote()
    {
        var (_, _, _, action) = Setup();
        await action.ExecuteAsync(new ActionTarget(), default);

        var result = await action.VerifyAsync(new ActionTarget(), default);

        Assert.Equal(VerificationOutcome.Resolved, result.Outcome);
        Assert.Contains("USB002", result.Detail);
        Assert.Contains(QueueDriver, result.Detail);
    }

    [Fact]
    public async Task Verificacao_nao_resolve_se_o_windows_nao_criou_a_fila()
    {
        var (_, _, _, action) = Setup(createsQueueWithDriver: null);
        await action.ExecuteAsync(new ActionTarget(), default);

        var result = await action.VerifyAsync(new ActionTarget(), default);

        Assert.Equal(VerificationOutcome.NotResolved, result.Outcome);
        Assert.Contains("continua sem fila", result.Detail);
    }

    [Fact]
    public async Task Verificacao_nao_resolve_se_a_fila_veio_com_outro_driver()
    {
        var (_, _, _, action) = Setup(createsQueueWithDriver: "Generic / Text Only");
        await action.ExecuteAsync(new ActionTarget(), default);

        var result = await action.VerifyAsync(new ActionTarget(), default);

        Assert.Equal(VerificationOutcome.NotResolved, result.Outcome);
        Assert.Contains("Generic / Text Only", result.Detail);
    }

    [Fact]
    public async Task Verificacao_inconclusiva_se_a_impressora_foi_desconectada()
    {
        var (_, connection, _, action) = Setup(createsQueueWithDriver: null);
        connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([]);

        Assert.Equal(VerificationOutcome.Inconclusive, (await action.VerifyAsync(new ActionTarget(), default)).Outcome);
    }

    [Fact]
    public async Task Verificacao_inconclusiva_se_a_leitura_falha()
    {
        var (_, connection, _, action) = Setup();
        connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Fail(SourceStatus.PermissionDenied, "negado");

        Assert.Equal(VerificationOutcome.Inconclusive, (await action.VerifyAsync(new ActionTarget(), default)).Outcome);
    }

    // ---- Pelo pipeline de verdade: pré-condição → confirmação → execução → verificação ----

    [Fact]
    public async Task Pelo_pipeline_com_confirmacao_instala_e_so_entao_diz_resolvido()
    {
        var (_, _, executor, action) = Setup();
        var user = new FakeUserInteraction().WillConfirm(true);

        var record = await new RemediationPipeline(new InMemoryAuditLog()).RunAsync(action, new ActionTarget(), user);

        Assert.Equal(ActionStatus.Resolved, record.Status);
        Assert.Single(executor.Requests);
        Assert.Equal(ActionLevel.N2, Assert.Single(user.Confirmed).Level);
    }

    [Fact]
    public async Task Pelo_pipeline_sem_confirmacao_nada_e_pedido_ao_executor()
    {
        var (_, _, executor, action) = Setup();

        var record = await new RemediationPipeline(new InMemoryAuditLog()).RunAsync(action, new ActionTarget(), new FakeUserInteraction().WillConfirm(false));

        Assert.Equal(ActionStatus.NotConfirmed, record.Status);
        Assert.Empty(executor.Requests);
    }

    [Fact]
    public async Task Pelo_pipeline_assinatura_recusada_pelo_executor_nao_vira_resolvido()
    {
        var (_, _, executor, action) = Setup();
        executor.Result = new ExecutionResult(ExecutionOutcome.Refused, "o pacote do driver não passou na conferência de segurança");

        var record = await new RemediationPipeline(new InMemoryAuditLog()).RunAsync(action, new ActionTarget(), new FakeUserInteraction().WillConfirm(true));

        Assert.NotEqual(ActionStatus.Resolved, record.Status);
    }
}
