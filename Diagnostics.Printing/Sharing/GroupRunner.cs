namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <param name="Applied">Os passos que deram certo, na ordem, incluindo o reinício quando houve.</param>
public sealed record GroupResult(IReadOnlyList<string> Applied, IReadOnlyList<string> Failed, bool Restarted, string? Secret);

/// <summary>
/// Aplica um grupo de passos e, no fim, reinicia o serviço UMA vez se algum passo que só vale depois do reinício mudou algo de
/// fato. Só depois disso faz sentido tentar conectar.
/// </summary>
public static class GroupRunner
{
    public const string SpoolerRestart = "printing.spooler.restart";
    public const string ServerRestart = "printing.server.restart";

    public static async Task<GroupResult> ApplyAsync(
        ISharingStepRunner runner, KnowledgeTable table, IReadOnlyList<string> steps, CancellationToken ct)
    {
        var applied = new List<string>();
        var failed = new List<string>();
        var effects = new HashSet<string>(StringComparer.Ordinal);
        string? secret = null;

        foreach (var id in steps)
        {
            ct.ThrowIfCancellationRequested();
            var result = await runner.ApplyAsync(id, ct);
            if (!result.Applied) { failed.Add(id); continue; }
            applied.Add(id);
            secret = result.Secret ?? secret;
            if (result.Changed) effects.Add(table.Step(id).Effect);
        }

        var restarted = false;
        foreach (var (effect, restart) in new[] { ("server-service-restart", ServerRestart), ("spooler-restart", SpoolerRestart) })
        {
            if (!effects.Contains(effect)) continue;
            var result = await runner.ApplyAsync(restart, ct);
            (result.Applied ? applied : failed).Add(restart);
            restarted |= result.Applied;
        }
        return new GroupResult(applied, failed, restarted, secret);
    }
}
