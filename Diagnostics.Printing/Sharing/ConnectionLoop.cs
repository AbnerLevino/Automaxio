using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>
/// O ciclo do cliente: tenta conectar; se der erro, a política escolhe os passos (comando do erro, até duas rodadas) e, se
/// ainda falhar, o pacote completo, tentando de novo depois de CADA passo e parando na primeira vez que conecta. Cada tentativa
/// é entregue a <paramref name="progress"/>, para a linha do tempo guardar o que o cérebro vai estudar.
/// Só decide e repete: não sabe nada de Windows nem de tela (conector, executor de passos e aprovação são interfaces).
/// </summary>
public sealed class ConnectionLoop(
    ISharedPrinterConnector connector, ISharingStepRunner runner, INextStepPolicy policy, IStepApproval approval,
    int tableVersion, IProgress<ConnectAttempt>? progress = null)
{
    public async Task<ConnectionOutcome> RunAsync(CancellationToken cancellationToken = default)
    {
        var attempts = new List<ConnectAttempt>();
        var applied = new List<string>();
        var targetedRounds = 0;
        var packageUsed = false;

        async Task<ConnectAttempt> AttemptAsync(string phase, IReadOnlyList<string> justApplied)
        {
            var result = await connector.TryConnectAsync(cancellationToken);
            var attempt = new ConnectAttempt(attempts.Count + 1, phase, result.Connected ? null : result.ErrorCode, justApplied, result.Connected, tableVersion);
            attempts.Add(attempt);
            progress?.Report(attempt);
            return attempt;
        }

        async Task<List<string>> ApplyAsync(IEnumerable<string> steps)
        {
            var done = new List<string>();
            foreach (var id in steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await runner.ApplyAsync(id, cancellationToken);
                if (!result.Applied) continue;
                applied.Add(id);
                done.Add(id);
            }
            return done;
        }

        ConnectionOutcome Outcome(ConnectionStatus status, string? reason = null) => new(status, attempts, applied, reason);

        var last = await AttemptAsync(SharingTimeline.Initial, []);
        while (!last.Connected)
        {
            var next = policy.Decide(new PolicyState(last.ErrorCode, targetedRounds, packageUsed, applied.ToHashSet(StringComparer.Ordinal)));
            switch (next)
            {
                case NextStep.GiveUp give:
                    return Outcome(ConnectionStatus.Failed, give.Reason);

                case NextStep.Targeted targeted:
                {
                    if (!await approval.ApproveAsync(targeted, cancellationToken)) return Outcome(ConnectionStatus.Declined, "A pessoa preferiu não aplicar os passos.");
                    var done = await ApplyAsync(targeted.Steps);
                    targetedRounds++;
                    if (done.Count > 0) last = await AttemptAsync(SharingTimeline.Targeted, done);   // nada aplicado: não adianta tentar de novo
                    break;
                }

                case NextStep.Package package:
                {
                    if (!await approval.ApproveAsync(package, cancellationToken)) return Outcome(ConnectionStatus.Declined, "A pessoa preferiu não aplicar o pacote.");
                    packageUsed = true;
                    foreach (var id in package.Steps)
                    {
                        var done = await ApplyAsync([id]);
                        if (done.Count == 0) continue;
                        last = await AttemptAsync(SharingTimeline.Package, done);
                        if (last.Connected) break;
                    }
                    break;
                }
            }
        }

        return Outcome(ConnectionStatus.Connected);
    }
}
