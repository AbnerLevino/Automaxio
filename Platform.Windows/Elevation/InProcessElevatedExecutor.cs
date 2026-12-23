using AutomationPlatform.Contracts;

namespace AutomationPlatform.Platform.Windows.Elevation;

/// <summary>
/// O executor para quando o PRÓPRIO programa já roda como administrador (o exe "sempre administrador"): em vez de abrir outro
/// processo com outro aviso do Windows, faz a mesma coisa aqui dentro. Passa pelo mesmo caminho do executor separado: a
/// mesma lista fixa de ações, os mesmos parâmetros validados e a mesma revalidação da condição de agir
/// (<see cref="ElevatedActionRunner"/>). Existe porque o arquivo único engole o <c>Host.Elevated.exe</c>: não há executor ao lado.
/// </summary>
public sealed class InProcessElevatedExecutor(ElevatedActionRunner runner) : IElevatedExecutor
{
    public async Task<ExecutionResult> RunAsync(string actionId, ActionTarget target, CancellationToken cancellationToken)
    {
        // Mesmas regras do lançador: só ids da lista fixa, com parâmetros que cabem sem ambiguidade.
        if (!ElevatedProtocol.AllowedActions.Contains(actionId, StringComparer.Ordinal))
            return new ExecutionResult(ExecutionOutcome.Refused, "essa ação não está na lista de ações permitidas.");
        if (target.PrinterName is not null && !ElevatedProtocol.IsValidPrinterName(target.PrinterName))
            return new ExecutionResult(ExecutionOutcome.Refused, "o pedido tem valores que não são aceitos.");
        if (target.NewName is not null && !ElevatedProtocol.IsValidPrinterName(target.NewName))
            return new ExecutionResult(ExecutionOutcome.Refused, "o pedido tem valores que não são aceitos.");

        List<string> arguments = ["--action", actionId];
        if (target.PrinterName is not null) arguments.AddRange(["--printer", target.PrinterName]);
        if (target.NewName is not null) arguments.AddRange(["--novo-nome", target.NewName]);
        // Aqui dentro a evidência volta direto na memória, sem arquivo.
        var (exitCode, report) = await runner.RunWithReportAsync([.. arguments], cancellationToken);
        return ElevatedProtocol.ToResult(exitCode) with { Output = report?.ToText() };
    }
}
