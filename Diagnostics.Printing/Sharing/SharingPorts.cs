using System.Text.RegularExpressions;
using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>O estado de compartilhamento de uma fila. <see cref="ShareName"/> null = sem nome.</summary>
public sealed record ShareState(bool Shared, string? ShareName);

/// <summary>Lê e liga o compartilhamento de uma impressora (a implementação real usa o WMI).</summary>
public interface IPrinterSharing
{
    /// <summary>null = o Windows não encontrou a impressora.</summary>
    Task<ShareState?> GetAsync(string printerName, CancellationToken cancellationToken);
    Task<ControlResult> EnableAsync(string printerName, string shareName, CancellationToken cancellationToken);
    /// <summary>Desliga o compartilhamento (é como o histórico desfaz o passo de compartilhar).</summary>
    Task<ControlResult> DisableAsync(string printerName, CancellationToken cancellationToken);
}

/// <summary>Dados deste computador para o cartão do servidor e para o relatório.</summary>
public interface INetworkInfo
{
    string ComputerName { get; }
    /// <summary>Endereços IPv4 da rede local (sem loopback nem link-local).</summary>
    IReadOnlyList<string> Addresses { get; }
    /// <summary>A versão do Windows, como "Windows 10.0.26100": entra no relatório porque o comportamento muda entre versões.</summary>
    string WindowsVersion { get; }
}

/// <param name="ErrorCode">Preenchido quando não foi possível listar (acesso negado, caminho não encontrado...).</param>
public sealed record ShareListResult(IReadOnlyList<string> Printers, int? ErrorCode = null);

/// <summary>O lado da rede do cliente: listar as impressoras compartilhadas de um servidor e conectar a uma delas.</summary>
public interface ISharedPrinterNetwork
{
    Task<ShareListResult> ListPrintersAsync(string server, CancellationToken cancellationToken);
    Task<ConnectionResult> ConnectAsync(string uncPath, CancellationToken cancellationToken);
}

/// <summary>O que a pessoa digitou, já entendido: o servidor e, se ela digitou o caminho completo, o nome da impressora.</summary>
public sealed record SharingTarget(string Server, string? Share, bool IsIp)
{
    public string Kind => IsIp ? "ip" : "name";
}

/// <summary>
/// O endereço do servidor que a pessoa digita. Só letras, números, ponto e hífen: nada que vire comando nem caminho estranho.
/// Aceita "SERVIDOR", "192.168.0.10", "\\SERVIDOR" e "\\SERVIDOR\Impressora".
/// </summary>
public static partial class SharingAddress
{
    [GeneratedRegex(@"^[A-Za-z0-9]([A-Za-z0-9._\-]{0,251}[A-Za-z0-9])?$")]
    private static partial Regex HostPattern();

    [GeneratedRegex(@"^[A-Za-z0-9 _.\-()]{1,80}$")]
    private static partial Regex SharePattern();

    [GeneratedRegex(@"^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$")]
    private static partial Regex Ipv4Pattern();

    public static SharingTarget? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var value = text.Trim().TrimStart('\\');
        string? share = null;
        var slash = value.IndexOf('\\');
        if (slash >= 0)
        {
            share = value[(slash + 1)..].Trim();
            value = value[..slash];
            if (share.Length > 0 && !SharePattern().IsMatch(share)) return null;
            if (share.Length == 0) share = null;
        }

        if (!HostPattern().IsMatch(value)) return null;
        var ip = Ipv4Pattern().Match(value);
        var isIp = ip.Success;
        if (isIp && ip.Groups.Cast<Group>().Skip(1).Any(g => int.Parse(g.Value) > 255)) return null;
        return new SharingTarget(value, share, isIp);
    }

    /// <summary>
    /// O nome que a pessoa digitou para o compartilhamento, se o Windows o aceita: de 1 a 80 caracteres, sem
    /// <c>\ / : * ? " &lt; &gt; | [ ] ; = , +</c>, sem caracteres de controle e sem terminar em espaço ou ponto.
    /// </summary>
    public static bool TryShareName(string? text, out string name)
    {
        name = (text ?? "").Trim();
        return name.Length is >= 1 and <= 80
            && !name.Any(c => char.IsControl(c) || @"\/:*?""<>|[];=,+".Contains(c))
            && !name.EndsWith('.');
    }

    /// <summary>Um nome de compartilhamento curto e seguro, a partir do nome da fila ("Elgin i7 (USB)" → "Elgin-i7-USB").</summary>
    public static string SuggestShareName(string printerName)
    {
        var chars = printerName.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var name = Regex.Replace(new string(chars), "-{2,}", "-").Trim('-');
        if (name.Length == 0) name = "Impressora";
        return name.Length > 31 ? name[..31].TrimEnd('-') : name;
    }
}

/// <summary>
/// Liga o compartilhamento de uma impressora (N2: exige administrador). A pré-condição e a verificação LEEM o estado de novo:
/// "resolvido" só sai se o Windows mostra a fila compartilhada com o nome combinado.
/// </summary>
public sealed class SharePrinterAction(IPrinterSharing sharing, string shareName) : IRemediationAction
{
    public string Id => PrinterActionIds.SharePrinter;
    public string DisplayName => "Compartilhar a impressora";
    public ActionLevel Level => ActionLevel.N2;

    public string DescribeForConfirmation(ActionTarget target) =>
        $"Vou compartilhar a impressora \"{target.PrinterName}\" com o nome \"{shareName}\", para os outros computadores da rede poderem usá-la. Não mexo em mais nada nela.";

    public async Task<PreconditionResult> CheckPreconditionAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        if (target.PrinterName is null) return PreconditionResult.Not("não foi dito qual impressora compartilhar.");
        return await sharing.GetAsync(target.PrinterName, cancellationToken) switch
        {
            null => PreconditionResult.Not($"não encontrei a impressora \"{target.PrinterName}\"."),
            { Shared: true } => PreconditionResult.Not("a impressora já está compartilhada."),
            _ => PreconditionResult.Ok
        };
    }

    public async Task<ExecutionResult> ExecuteAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        var result = await sharing.EnableAsync(target.PrinterName!, shareName, cancellationToken);
        return result.Succeeded
            ? new ExecutionResult(ExecutionOutcome.Done)
            : new ExecutionResult(ExecutionOutcome.Failed, result.Detail ?? "o Windows não permitiu compartilhar.");
    }

    public async Task<VerificationResult> VerifyAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        var state = await sharing.GetAsync(target.PrinterName!, cancellationToken);
        if (state is null) return new VerificationResult(VerificationOutcome.Inconclusive, "não consegui ler o estado da impressora.");
        return state.Shared && string.Equals(state.ShareName, shareName, StringComparison.OrdinalIgnoreCase)
            ? new VerificationResult(VerificationOutcome.Resolved, $"a impressora aparece compartilhada como \"{shareName}\".")
            : new VerificationResult(VerificationOutcome.NotResolved, "o Windows ainda mostra a impressora sem compartilhamento.");
    }
}
