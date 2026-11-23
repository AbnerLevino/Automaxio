using AutomationPlatform.Contracts;

namespace AutomationPlatform.Tools.DemoSeeder;

/// <summary>Em qual pergunta o usuário "some" (perfil de abandono).</summary>
public enum Question { Choose, Confirm, Physical, Resolved }

/// <summary>
/// O usuário do atendimento de demonstração: responde o que o perfil programou, na ordem em que as perguntas chegam.
/// Diferente do FakeUserInteraction dos testes, pergunta sem resposta programada não quebra: recebe a resposta segura
/// (não confirma, não faz, não pôde testar), que é o que um usuário apressado faria.
/// </summary>
public sealed class ScriptedUser(DemoProfile profile) : IUserInteraction
{
    private readonly Queue<bool> _confirmations = new(profile.Confirms);
    private readonly Queue<PhysicalActionReply> _physical = new(profile.Physical);
    private readonly Queue<ResolutionAnswer> _resolved = new(profile.Resolved);
    private readonly TaskCompletionSource _stalled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completa quando o usuário parou de responder (perfil de abandono).</summary>
    public Task Stalled => _stalled.Task;

    public async Task<bool> ConfirmAsync(ConfirmationPrompt prompt, CancellationToken cancellationToken)
    {
        await StallIfAsync(Question.Confirm, cancellationToken);
        return _confirmations.TryDequeue(out var answer) && answer;
    }

    public async Task<Choice?> ChooseAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken)
    {
        await StallIfAsync(Question.Choose, cancellationToken);
        if (profile.CancelChoice) return null;
        return options.FirstOrDefault(o => o.Id == profile.Printer)
            ?? throw new InvalidOperationException(
                $"Perfil '{profile.Name}': a impressora '{profile.Printer}' não está entre as opções ({string.Join(", ", options.Select(o => o.Id))}).");
    }

    public async Task<PhysicalActionReply> RequestPhysicalActionAsync(string instruction, CancellationToken cancellationToken)
    {
        await StallIfAsync(Question.Physical, cancellationToken);
        return _physical.TryDequeue(out var reply) ? reply : PhysicalActionReply.Skipped;
    }

    public async Task<ResolutionAnswer> AskIfResolvedAsync(string question, CancellationToken cancellationToken)
    {
        await StallIfAsync(Question.Resolved, cancellationToken);
        return _resolved.TryDequeue(out var answer) ? answer : ResolutionAnswer.CannotTest;
    }

    /// <summary>Na pergunta do abandono, avisa que parou e fica esperando até o atendimento ser cancelado.</summary>
    private async Task StallIfAsync(Question question, CancellationToken ct)
    {
        if (profile.AbandonAt != question) return;
        _stalled.TrySetResult();
        await Task.Delay(Timeout.Infinite, ct);
    }
}
