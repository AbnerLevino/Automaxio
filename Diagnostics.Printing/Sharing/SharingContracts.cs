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
public sealed record StepResult(bool Applied, string Detail, string? Secret = null, bool Changed = true);

/// <summary>Aplica um passo do catálogo, pelo id. Só ids do catálogo; nunca texto livre.</summary>
public interface ISharingStepRunner
{
    Task<StepResult> ApplyAsync(string stepId, CancellationToken cancellationToken);
}

/// <summary>O que o ciclo vai fazer a seguir.</summary>
public abstract record NextStep
{
    /// <summary>Os passos que a tabela manda para o último erro.</summary>
    public sealed record Targeted(IReadOnlyList<string> Steps, int Error) : NextStep;
    /// <summary>O pacote completo: tenta depois de cada passo.</summary>
    public sealed record Package(IReadOnlyList<string> Steps) : NextStep;
    public sealed record GiveUp(string Reason) : NextStep;
}

/// <summary>O que a política precisa saber para decidir.</summary>
public sealed record PolicyState(int? LastError, int TargetedRounds, bool PackageUsed, IReadOnlySet<string> Applied);

/// <summary>
/// O ponto de troca do "cérebro": quem decide o próximo passo. Hoje é <see cref="RulesTablePolicy"/> (lê a tabela); no
/// futuro pode ser outra implementação que use as estatísticas dos atendimentos, sem mexer no ciclo.
/// </summary>
public interface INextStepPolicy
{
    NextStep Decide(PolicyState state);
}

/// <summary>Pede a aprovação da pessoa antes de aplicar passos. Pacote: UMA aprovação para a lista inteira.</summary>
public interface IStepApproval
{
    Task<bool> ApproveAsync(NextStep step, CancellationToken cancellationToken);
}

public enum ConnectionStatus { Connected, Failed, Declined }

public sealed record ConnectionOutcome(
    ConnectionStatus Status, IReadOnlyList<ConnectAttempt> Attempts, IReadOnlyList<string> Applied, string? Reason);
