using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>
/// O ciclo do cliente: tenta conectar; se der erro, a política diz o que fazer. Os passos vão em grupos, com no máximo um
/// reinício no fim de cada um, e só depois vem a nova tentativa. Cada tentativa é entregue a <paramref name="progress"/>.
/// Só decide e repete: não sabe nada de Windows nem de tela.
/// </summary>
public sealed class ConnectionLoop(
    ISharedPrinterConnector connector, ISharingStepRunner runner, INextStepPolicy policy, IStepApproval approval,
    KnowledgeTable table, IProgress<ConnectAttempt>? progress = null, IReadOnlyDictionary<string, string>? context = null)
{
    private const int MaxServerFixes = 3;

    public async Task<ConnectionOutcome> RunAsync(CancellationToken cancellationToken = default)
    {
        var attempts = new List<ConnectAttempt>();
        var applied = new List<string>();
        var tried = new HashSet<string>(StringComparer.Ordinal);
        var targetedRounds = 0;
        var packageUsed = false;
        var serverFixes = 0;

        async Task<ConnectAttempt> AttemptAsync(string phase, IReadOnlyList<string> justApplied, IReadOnlyList<string> groups, bool restarted)
        {
            var result = await connector.TryConnectAsync(cancellationToken);
            var attempt = new ConnectAttempt(attempts.Count + 1, phase, result.Connected ? null : result.ErrorCode, justApplied, result.Connected, table.Version)
                { Groups = groups, Restarted = restarted, Context = context };
            attempts.Add(attempt);
            progress?.Report(attempt);
            return attempt;
        }

        async Task<GroupResult> ApplyAsync(GroupPlan plan)
        {
            var result = await GroupRunner.ApplyAsync(runner, table, plan.Steps, cancellationToken);
            tried.UnionWith(plan.Steps);
            applied.AddRange(result.Applied);
            return result;
        }

        ConnectionOutcome Outcome(ConnectionStatus status, string? reason = null) => new(status, attempts, applied, reason);

        var last = await AttemptAsync(SharingTimeline.Initial, [], [], false);
        while (!last.Connected)
        {
            var seenBefore = attempts.Count(a => a.ErrorCode == last.ErrorCode) - 1;
            var next = policy.Decide(new PolicyState(last.ErrorCode, targetedRounds, packageUsed, tried, seenBefore));
            switch (next)
            {
                case NextStep.GiveUp give:
                    return Outcome(ConnectionStatus.Failed, give.Reason);

                case NextStep.ServerSide server:
                    if (serverFixes >= MaxServerFixes || !await approval.RetryAfterServerFixAsync(server, cancellationToken))
                        return Outcome(ConnectionStatus.ServerSide, server.Guidance);
                    serverFixes++;
                    last = await AttemptAsync(SharingTimeline.Retry, [], [], false);
                    break;

                case NextStep.Retry:
                    last = await AttemptAsync(SharingTimeline.Retry, [], [], false);
                    break;

                case NextStep.Targeted targeted:
                {
                    if (!await approval.ApproveAsync(targeted, cancellationToken)) return Outcome(ConnectionStatus.Declined, "A pessoa preferiu não aplicar os passos.");
                    var done = new List<string>();
                    var groups = new List<string>();
                    var restarted = false;
                    foreach (var plan in targeted.Groups)
                    {
                        var result = await ApplyAsync(plan);
                        if (result.Applied.Count == 0) continue;
                        done.AddRange(result.Applied);
                        groups.Add(plan.Id);
                        restarted |= result.Restarted;
                    }
                    targetedRounds++;
                    if (done.Count > 0) last = await AttemptAsync(SharingTimeline.Targeted, done, groups, restarted);   // nada aplicado: não adianta tentar
                    break;
                }

                case NextStep.Package package:
                {
                    if (!await approval.ApproveAsync(package, cancellationToken)) return Outcome(ConnectionStatus.Declined, "A pessoa preferiu não aplicar o pacote.");
                    packageUsed = true;
                    foreach (var plan in package.Groups)
                    {
                        var result = await ApplyAsync(plan);
                        if (result.Applied.Count == 0) continue;
                        var before = last.ErrorCode;
                        last = await AttemptAsync(SharingTimeline.Package, result.Applied, [plan.Id], result.Restarted);
                        if (last.Connected) break;
                        // Erro novo que é do servidor: parar o pacote e deixar a política orientar.
                        if (last.ErrorCode != before && policy.Decide(new PolicyState(last.ErrorCode, targetedRounds, true, tried, 0)) is NextStep.ServerSide) break;
                    }
                    break;
                }
            }
        }

        return Outcome(ConnectionStatus.Connected);
    }
}
