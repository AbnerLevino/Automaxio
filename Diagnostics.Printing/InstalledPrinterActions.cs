using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// O que o cartão "Sua impressora está no Windows" muda numa fila. Uma porta pequena e nomeada; a versão real fica em
/// Platform.Windows. Nada aqui apaga coisa nenhuma.
/// </summary>
public interface IPrinterSettings
{
    /// <summary>O usuário atual pode administrar a fila (o direito de renomear)? null = não foi possível saber. Só pergunta, não muda nada.</summary>
    Task<bool?> CanAdministerAsync(string printerName, CancellationToken cancellationToken);

    /// <summary>Muda o nome da fila, como o usuário atual.</summary>
    Task<ControlResult> RenameAsync(string printerName, string newName, CancellationToken cancellationToken);

    /// <summary>Marca a fila como padrão do usuário atual (a padrão é por usuário: nunca pelo executor elevado).</summary>
    Task<ControlResult> SetDefaultAsync(string printerName, CancellationToken cancellationToken);
}

/// <summary>As regras do nome de uma fila. Regra pura: o motivo da recusa, ou null quando o nome serve.</summary>
public static class PrinterNameRules
{
    /// <summary>O Windows aceita nomes de impressora local até perto de 220 caracteres; fica abaixo disso.</summary>
    public const int MaxLength = 200;

    public static string? Problem(string? newName, string currentName, IReadOnlyList<string> existingNames)
    {
        var name = newName?.Trim() ?? "";
        if (name.Length == 0) return "O nome não pode ficar vazio.";
        if (name.Length > MaxLength) return $"O nome pode ter no máximo {MaxLength} caracteres.";
        if (name.Any(c => char.IsControl(c) || c is '\\' or ',' or '"'))
            return "O nome não pode ter barra invertida (\\), vírgula nem aspas.";
        if (existingNames.Any(n => !string.Equals(n.Trim(), currentName.Trim(), StringComparison.OrdinalIgnoreCase)
                                   && string.Equals(n.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            return "Já existe outra impressora com esse nome.";
        return null;
    }
}

/// <summary>
/// Muda o nome de uma fila pelo cartão. N1 quando o usuário pode administrar a fila; N2 quando não pode (o cartão avisou antes e o
/// nome vai pelo executor elevado, que valida de novo). Pré-condição e verificação LEEM as filas: "resolvido" só quando o nome
/// novo existe e o antigo não.
/// </summary>
public sealed class RenamePrinterAction(
    IPrintSystemProvider system, IPrinterSettings settings, IElevatedExecutor elevated, bool needsAdministrator) : IRemediationAction
{
    public string Id => PrinterActionIds.RenamePrinter;
    public string DisplayName => "Mudar o nome da impressora";
    public ActionLevel Level => needsAdministrator ? ActionLevel.N2 : ActionLevel.N1;

    public string DescribeForConfirmation(ActionTarget target) =>
        $"Mudar o nome da impressora '{target.PrinterName}' para '{target.NewName?.Trim()}'." +
        (needsAdministrator ? " Isso pede a aprovação de um administrador." : "");

    public async Task<PreconditionResult> CheckPreconditionAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        if (target.PrinterName is null || target.NewName is null) return PreconditionResult.Not("faltou a impressora ou o nome novo.");
        var queues = await system.GetPrinterStatesAsync(cancellationToken);
        if (!queues.IsConsulted) return PreconditionResult.Not("não foi possível ler as impressoras.");
        var names = queues.Items.Select(q => q.Name).ToList();
        if (!names.Contains(target.PrinterName, StringComparer.OrdinalIgnoreCase))
            return PreconditionResult.Not($"não encontrei a impressora '{target.PrinterName}'.");
        return PrinterNameRules.Problem(target.NewName, target.PrinterName, names) is { } problem
            ? PreconditionResult.Not(problem)
            : PreconditionResult.Ok;
    }

    public async Task<ExecutionResult> ExecuteAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        var clean = target with { NewName = target.NewName!.Trim() };
        if (needsAdministrator) return await elevated.RunAsync(Id, clean, cancellationToken);

        var result = await settings.RenameAsync(clean.PrinterName!, clean.NewName!, cancellationToken);
        return result.Succeeded
            ? new ExecutionResult(ExecutionOutcome.Done)
            : new ExecutionResult(ExecutionOutcome.Failed, result.AccessDenied
                ? "o Windows não deixou mudar o nome sem a aprovação de um administrador"
                : result.Detail);
    }

    public async Task<VerificationResult> VerifyAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        var queues = await system.GetPrinterStatesAsync(cancellationToken);
        if (!queues.IsConsulted) return new VerificationResult(VerificationOutcome.Inconclusive, "não foi possível ler as impressoras de novo.");
        var names = queues.Items.Select(q => q.Name).ToList();
        var newName = target.NewName!.Trim();
        var hasNew = names.Contains(newName, StringComparer.OrdinalIgnoreCase);
        var hasOld = !string.Equals(newName, target.PrinterName, StringComparison.OrdinalIgnoreCase)
                     && names.Contains(target.PrinterName!, StringComparer.OrdinalIgnoreCase);
        return hasNew && !hasOld
            ? new VerificationResult(VerificationOutcome.Resolved, $"a impressora agora se chama '{newName}'.")
            : new VerificationResult(VerificationOutcome.NotResolved, $"o Windows continua mostrando a impressora como '{target.PrinterName}'.");
    }
}

/// <summary>
/// Marca a fila como padrão pelo cartão (N1, como o usuário atual: a padrão é por usuário). "Resolvido" só quando a leitura nova
/// mostra a fila como padrão.
/// </summary>
public sealed class MakeDefaultPrinterAction(IPrintSystemProvider system, IPrinterSettings settings) : IRemediationAction
{
    public string Id => PrinterActionIds.MakeDefaultFromCard;
    public string DisplayName => "Usar como impressora padrão";
    public ActionLevel Level => ActionLevel.N1;

    public string DescribeForConfirmation(ActionTarget target) => $"Usar '{target.PrinterName}' como impressora padrão.";

    public async Task<PreconditionResult> CheckPreconditionAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        var queues = await system.GetPrinterStatesAsync(cancellationToken);
        if (!queues.IsConsulted) return PreconditionResult.Not("não foi possível ler as impressoras.");
        return queues.Items.Any(q => string.Equals(q.Name, target.PrinterName, StringComparison.OrdinalIgnoreCase))
            ? PreconditionResult.Ok
            : PreconditionResult.Not($"não encontrei a impressora '{target.PrinterName}'.");
    }

    public async Task<ExecutionResult> ExecuteAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        var result = await settings.SetDefaultAsync(target.PrinterName!, cancellationToken);
        return result.Succeeded ? new ExecutionResult(ExecutionOutcome.Done) : new ExecutionResult(ExecutionOutcome.Failed, result.Detail);
    }

    public async Task<VerificationResult> VerifyAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        var queues = await system.GetPrinterStatesAsync(cancellationToken);
        if (!queues.IsConsulted) return new VerificationResult(VerificationOutcome.Inconclusive, "não foi possível ler as impressoras de novo.");
        var printer = queues.Items.FirstOrDefault(q => string.Equals(q.Name, target.PrinterName, StringComparison.OrdinalIgnoreCase));
        return printer?.IsDefault switch
        {
            true => new VerificationResult(VerificationOutcome.Resolved, $"'{target.PrinterName}' agora é a impressora padrão."),
            false => new VerificationResult(VerificationOutcome.NotResolved, $"o Windows não mostra '{target.PrinterName}' como padrão."),
            null => new VerificationResult(VerificationOutcome.Inconclusive, "o Windows não informou qual é a padrão.")
        };
    }
}
