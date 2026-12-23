using AutomationPlatform.Contracts;
using AutomationPlatform.Engine;

namespace AutomationPlatform.Tests;

/// <summary>A evidência da execução chega ao registro da ação (e daí ao relatório) sem decidir nada.</summary>
public class ExecutionOutputTests
{
    private sealed class Action(ExecutionResult execution, VerificationOutcome verification = VerificationOutcome.Resolved) : IRemediationAction
    {
        public string Id => "teste.acao";
        public string DisplayName => "Ação de teste";
        public ActionLevel Level => ActionLevel.N2;
        public string DescribeForConfirmation(ActionTarget target) => "pode?";
        public Task<PreconditionResult> CheckPreconditionAsync(ActionTarget target, CancellationToken ct) => Task.FromResult(PreconditionResult.Ok);
        public Task<ExecutionResult> ExecuteAsync(ActionTarget target, CancellationToken ct) => Task.FromResult(execution);
        public Task<VerificationResult> VerifyAsync(ActionTarget target, CancellationToken ct) => Task.FromResult(new VerificationResult(verification, "relido"));
    }

    private static Task<ActionRecord> Run(IRemediationAction action) =>
        new RemediationPipeline(new InMemoryAuditLog()).RunAsync(action, new ActionTarget(), new FakeUserInteraction().WillConfirm(true));

    [Fact]
    public async Task Saida_da_execucao_vai_para_o_registro_e_quem_decide_e_a_verificacao()
    {
        var record = await Run(new Action(new ExecutionResult(ExecutionOutcome.Done, null, "pnputil: código de saída 3010."), VerificationOutcome.Resolved));

        Assert.Equal(ActionStatus.Resolved, record.Status);
        Assert.Equal("pnputil: código de saída 3010.", record.ExecutionOutput);
    }

    [Fact]
    public async Task Saida_tambem_fica_quando_a_execucao_falha()
    {
        var record = await Run(new Action(new ExecutionResult(ExecutionOutcome.Failed, "o executor não conseguiu concluir a ação.", "pnputil: código de saída 5.")));

        Assert.Equal(ActionStatus.ExecutionFailed, record.Status);
        Assert.Equal("pnputil: código de saída 5.", record.ExecutionOutput);
    }

    [Fact]
    public async Task Detalhe_que_ja_termina_em_ponto_nao_vira_ponto_duplicado()
    {
        var record = await Run(new Action(new ExecutionResult(ExecutionOutcome.Failed, "o Windows respondeu com o código 5.")));

        Assert.Equal("A ação não foi concluída: o Windows respondeu com o código 5.", record.Summary);
    }

    [Fact]
    public void Campo_novo_e_opcional_no_json_do_relatorio()
    {
        var record = new ActionRecord
        {
            ActionId = "a", DisplayName = "A", Level = ActionLevel.N1, StartedAtUtc = default, CompletedAtUtc = default,
            Status = ActionStatus.Resolved, Confirmed = true, Summary = "s", ExecutionOutput = "saída"
        };
        var report = new DiagnosticReport
        {
            DiagnosticId = "printing.not-printing", ExecutionStatus = ExecutionStatus.Completed, OverallStatus = OverallStatus.NoProblemDetected,
            StartedAtUtc = default, CompletedAtUtc = default, Summary = "s", Actions = [record]
        };
        var json = ReportSerializer.Serialize(report);

        Assert.Contains("\"executionOutput\": \"saída\"", json);
        Assert.Equal("1.4", ReportSerializer.Deserialize(json).SchemaVersion);
        var old = ReportSerializer.Deserialize(json.Replace("\"executionOutput\": \"saída\",", "").Replace(",\n      \"executionOutput\": \"saída\"", ""));
        Assert.Null(old.Actions.Single().ExecutionOutput);
    }
}
