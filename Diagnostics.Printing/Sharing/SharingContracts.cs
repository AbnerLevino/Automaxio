using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>O resultado de uma tentativa de conectar. <see cref="ErrorCode"/> é o código numérico do Windows (nunca o texto).</summary>
public sealed record ConnectionResult(bool Connected, int? ErrorCode = null)
{
    public static ConnectionResult Ok { get; } = new(true);
    public static ConnectionResult Failed(int code) => new(false, code);
}

/// <summary>Faz UMA tentativa de conectar ao alvo que já foi escolhido. É o "sensor" do ciclo: o código do erro decide o próximo passo.</summary>
public interface ISharedPrinterConnector
{
    Task<ConnectionResult> TryConnectAsync(CancellationToken cancellationToken);
}

/// <summary>Como terminou um passo. <see cref="Secret"/> (a senha gerada) é para a tela mostrar uma vez: NUNCA vai para relatório nem para log.</summary>
/// <param name="Changed">false = já estava assim: nada mudou, então nada precisa ser reiniciado por causa dele.</param>
public sealed record StepResult(bool Applied, string Detail, string? Secret = null, bool Changed = true)
{
    /// <summary>O valor lido antes e depois do passo, quando há um valor para comparar.</summary>
    public string? Before { get; init; }
    public string? After { get; init; }

    /// <summary>"> comando" e o que foi conferido, para o "Ver mais".</summary>
    public string Transcript(string? equivalent) =>
        $"> {equivalent}\n" + (!Applied ? $"falhou: {Detail}"
            : Before is null || After is null ? Detail
            : $"antes: {Before}   depois: {After}   conferido");
}

/// <summary>Aplica um passo do catálogo, pelo id. Só ids do catálogo; nunca texto livre.</summary>
public interface ISharingStepRunner
{
    Task<StepResult> ApplyAsync(string stepId, CancellationToken cancellationToken);
}

/// <summary>Os passos de um grupo que ainda faltam.</summary>
public sealed record GroupPlan(string Id, IReadOnlyList<string> Steps);

/// <summary>O que o ciclo vai fazer a seguir.</summary>
public abstract record NextStep
{
    /// <summary>Os grupos do último erro.</summary>
    public sealed record Targeted(IReadOnlyList<GroupPlan> Groups, int Error) : NextStep;
    /// <summary>Todos os grupos que faltam, tentando depois de cada um.</summary>
    public sealed record Package(IReadOnlyList<GroupPlan> Groups) : NextStep;
    /// <summary>Se resolve no computador da impressora: nada muda no cliente.</summary>
    public sealed record ServerSide(int? Error, string Guidance) : NextStep;
    /// <summary>Tentar de novo sem mudar nada.</summary>
    public sealed record Retry : NextStep;
    public sealed record GiveUp(string Reason) : NextStep;
}

/// <summary>O que a política precisa saber para decidir.</summary>
/// <param name="Tried">Os passos já tentados (aplicados ou não): não se repetem.</param>
/// <param name="SeenBefore">Quantas tentativas anteriores já deram o último erro.</param>
public sealed record PolicyState(int? LastError, int TargetedRounds, bool PackageUsed, IReadOnlySet<string> Tried, int SeenBefore = 0);

/// <summary>
/// O ponto de troca do "cérebro": quem decide o próximo passo. Hoje é <see cref="RulesTablePolicy"/> (lê a tabela); no
/// futuro pode ser outra implementação que use as estatísticas dos atendimentos, sem mexer no ciclo.
/// </summary>
public interface INextStepPolicy
{
    NextStep Decide(PolicyState state);
}

/// <summary>As perguntas do ciclo à pessoa.</summary>
public interface IStepApproval
{
    /// <summary>Pacote: UMA aprovação para a lista inteira.</summary>
    Task<bool> ApproveAsync(NextStep step, CancellationToken cancellationToken);
    /// <summary>Orienta o que fazer no servidor. true = já foi feito, tentar de novo.</summary>
    Task<bool> RetryAfterServerFixAsync(NextStep.ServerSide step, CancellationToken cancellationToken);
}

public enum ConnectionStatus { Connected, Failed, Declined, ServerSide }

public sealed record ConnectionOutcome(
    ConnectionStatus Status, IReadOnlyList<ConnectAttempt> Attempts, IReadOnlyList<string> Applied, string? Reason);
