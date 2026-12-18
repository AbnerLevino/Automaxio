using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Platform.Windows.Elevation;

namespace AutomationPlatform.Tests;

public class InProcessElevatedExecutorTests
{
    private sealed class FakeServices(ServiceState? state = ServiceState.Stopped, bool restartWorks = true) : IServiceControl
    {
        public int Restarts { get; private set; }
        public Task<ServiceState?> GetStateAsync(string serviceName, CancellationToken cancellationToken) => Task.FromResult(state);
        public Task<ControlResult> RestartAsync(string serviceName, CancellationToken cancellationToken)
        {
            Restarts++;
            return Task.FromResult(new ControlResult(restartWorks, restartWorks ? null : "falhou"));
        }
    }

    private sealed class Probe(bool elevated) : IElevationProbe
    {
        public bool IsElevated { get; } = elevated;
    }

    private static InProcessElevatedExecutor Build(FakeServices services, bool elevated = true) =>
        new(new ElevatedActionRunner(services, new Probe(elevated)));

    [Fact]
    public async Task Reinicia_o_servico_aqui_dentro_pela_mesma_lista_fixa()
    {
        var services = new FakeServices();

        var result = await Build(services).RunAsync(PrinterActionIds.RestartSpooler, new ActionTarget(), default);

        Assert.Equal(ExecutionOutcome.Done, result.Outcome);
        Assert.Equal(1, services.Restarts);
    }

    [Fact]
    public async Task Acao_fora_da_lista_e_recusada_sem_tocar_em_nada()
    {
        var services = new FakeServices();

        var result = await Build(services).RunAsync(PrinterActionIds.CancelStuckJobs, new ActionTarget(), default);

        Assert.Equal(ExecutionOutcome.Refused, result.Outcome);
        Assert.Equal(0, services.Restarts);
    }

    [Theory]
    [InlineData("Elgin \"i9\"")]
    [InlineData("Elgin\n")]
    [InlineData("fila\\")]
    public async Task Parametro_que_nao_e_aceito_e_recusado(string printer)
    {
        var services = new FakeServices();

        var result = await Build(services).RunAsync(PrinterActionIds.RestartSpooler, new ActionTarget(printer), default);

        Assert.Equal(ExecutionOutcome.Refused, result.Outcome);
        Assert.Equal(0, services.Restarts);
    }

    [Fact]
    public async Task Sem_elevacao_de_verdade_nada_e_feito()
    {
        var services = new FakeServices();

        var result = await Build(services, elevated: false).RunAsync(PrinterActionIds.RestartSpooler, new ActionTarget(), default);

        Assert.Equal(ExecutionOutcome.ElevationDenied, result.Outcome);
        Assert.Equal(0, services.Restarts);
    }

    [Fact]
    public async Task Servico_que_o_windows_nao_encontra_nao_e_reiniciado()
    {
        var services = new FakeServices(state: null);

        var result = await Build(services).RunAsync(PrinterActionIds.RestartSpooler, new ActionTarget(), default);

        Assert.Equal(ExecutionOutcome.Failed, result.Outcome);   // a condição para agir já não existe
        Assert.Equal(0, services.Restarts);
    }
}
