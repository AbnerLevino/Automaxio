using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;

namespace AutomationPlatform.Platform.Windows.Elevation;

/// <summary>
/// Um pedido já validado ao executor elevado: uma ação da lista fixa e, se couber, uma impressora.
/// <paramref name="RequestId"/> = o identificador aleatório que dá nome ao arquivo de resultado (<see cref="ElevatedResultFile"/>);
/// <paramref name="NewName"/> = só para renomear: o nome novo da impressora.
/// </summary>
public sealed record ElevatedRequest(string ActionId, string? Printer, Guid? RequestId = null, string? NewName = null);

/// <summary>
/// O "contrato" entre o app e o executor elevado: quais ações existem, como o pedido é escrito na linha de comando e
/// o que cada código de saída significa. Usado pelos dois lados, então não há duas versões da mesma regra.
/// <para>Decisão de desenho: o RESULTADO volta só pelo código de saída, e o app confirma o efeito lendo o estado de novo.
/// A evidência (saída do pnputil, motivo de um 3010) volta por um arquivo na pasta protegida do próprio executor, com o nome
/// que o pedido traz (<see cref="ElevatedResultFile"/>): nunca num caminho que usuário comum escolha ou altere (o risco
/// clássico de um processo elevado). O arquivo só informa; nada nele muda o caminho da ação.</para>
/// </summary>
public static class ElevatedProtocol
{
    /// <summary>A lista fixa. Qualquer outra ação é recusada. Cresce na fase F, uma ação por vez, com teste.</summary>
    public static IReadOnlyList<string> AllowedActions { get; } =
        [PrinterActionIds.RestartSpooler, PrinterActionIds.InstallArgoxDriver, PrinterActionIds.RenamePrinter];

    /// <summary>As ações que recebem o nome de uma impressora (e, renomear, o nome novo). As demais recusam o parâmetro.</summary>
    public static IReadOnlyList<string> ActionsWithPrinter { get; } = [PrinterActionIds.RenamePrinter];

    public const int Done = 0;
    public const int Failed = 10;
    /// <summary>Pedido inválido: ação fora da lista, parâmetro sobrando ou mal formado.</summary>
    public const int Refused = 20;
    /// <summary>A condição para agir não existe (mais).</summary>
    public const int PreconditionNotMet = 21;
    /// <summary>O processo não está elevado: nada foi feito.</summary>
    public const int NotElevated = 22;
    /// <summary>Instalar driver: o pacote não está na pasta do Automaxion (nada foi instalado).</summary>
    public const int PackageMissing = 23;
    /// <summary>Instalar driver: a assinatura do pacote não confere ou a pasta dele não é protegida (nada foi instalado).</summary>
    public const int PackageNotTrusted = 24;

    private const string ActionFlag = "--action";
    private const string PrinterFlag = "--printer";
    private const string RequestFlag = "--pedido";
    private const string NewNameFlag = "--novo-nome";
    private const int MaxPrinterLength = 256;

    /// <summary>As ações que devolvem evidência por arquivo (recebem <c>--pedido</c>): as de instalar driver.</summary>
    public static bool ReportsEvidence(string actionId) =>
        Diagnostics.Printing.Drivers.DriverCatalog.Default.FindByAction(actionId) is not null;

    /// <summary>Lê a linha de comando do executor. Estrito: qualquer coisa fora do formato esperado devolve null.</summary>
    public static ElevatedRequest? Parse(string[] args)
    {
        string? action = null, printer = null, request = null, newName = null;
        for (var i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length) return null;
            switch (args[i])
            {
                case ActionFlag when action is null: action = args[i + 1]; break;
                case PrinterFlag when printer is null: printer = args[i + 1]; break;
                case RequestFlag when request is null: request = args[i + 1]; break;
                case NewNameFlag when newName is null: newName = args[i + 1]; break;
                default: return null;   // flag desconhecida ou repetida
            }
        }
        if (action is null || !IsValidActionId(action)) return null;
        if (printer is not null && !IsValidPrinterName(printer)) return null;
        if (newName is not null && !IsValidPrinterName(newName)) return null;
        Guid? requestId = null;
        if (request is not null)
        {
            // Só 32 dígitos hexadecimais ("N"): vira nome de arquivo, então nada de barra, ponto ou outro formato.
            if (!Guid.TryParseExact(request, "N", out var parsed) || request.Any(char.IsUpper)) return null;
            requestId = parsed;
        }
        return new ElevatedRequest(action, printer, requestId, newName);
    }

    /// <summary>Escreve o pedido para a linha de comando. Null se algum valor não for aceitável (nada é lançado).</summary>
    public static string? BuildArguments(string actionId, string? printer, Guid? requestId = null, string? newName = null)
    {
        if (!IsValidActionId(actionId)) return null;
        if (printer is not null && !IsValidPrinterName(printer)) return null;
        if (newName is not null && !IsValidPrinterName(newName)) return null;
        var text = printer is null ? $"{ActionFlag} {actionId}" : $"{ActionFlag} {actionId} {PrinterFlag} \"{printer}\"";
        if (newName is not null) text += $" {NewNameFlag} \"{newName}\"";
        return requestId is { } id ? $"{text} {RequestFlag} {id:N}" : text;
    }

    /// <summary>Só letras minúsculas, dígitos, ponto e hífen, como "printing.spooler.restart".</summary>
    public static bool IsValidActionId(string id) =>
        id.Length is > 0 and <= 64 && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '-')
        && !id.StartsWith('.') && !id.EndsWith('.') && !id.Contains("..", StringComparison.Ordinal);

    /// <summary>Sem aspas, sem caracteres de controle e sem barra invertida no fim (que "escaparia" a aspa de fechamento).</summary>
    public static bool IsValidPrinterName(string name) =>
        name.Length is > 0 and <= MaxPrinterLength && !name.Any(c => char.IsControl(c) || c == '"') && !name.EndsWith('\\');

    /// <summary>Traduz o código de saída do executor no resultado que o pipeline entende.</summary>
    public static ExecutionResult ToResult(int exitCode) => exitCode switch
    {
        Done => new ExecutionResult(ExecutionOutcome.Done),
        Refused => new ExecutionResult(ExecutionOutcome.Refused, "o executor recusou o pedido."),
        PreconditionNotMet => new ExecutionResult(ExecutionOutcome.Failed, "a condição para agir já não existe."),
        NotElevated => new ExecutionResult(ExecutionOutcome.ElevationDenied, "o executor não recebeu a aprovação do administrador."),
        PackageMissing => new ExecutionResult(ExecutionOutcome.Failed, "o pacote do driver não está na pasta do Automaxion; nada foi instalado."),
        PackageNotTrusted => new ExecutionResult(ExecutionOutcome.Refused,
            "o pacote do driver não passou na conferência de segurança (assinatura diferente da esperada ou pasta que usuário comum altera); nada foi instalado."),
        Failed => new ExecutionResult(ExecutionOutcome.Failed, "o executor não conseguiu concluir a ação."),
        _ => new ExecutionResult(ExecutionOutcome.Failed, $"o executor terminou com um código inesperado ({exitCode}).")
    };
}
