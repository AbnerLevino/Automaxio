using System.Text;
using System.Text.Json;

namespace AutomationPlatform.Platform.Windows.Elevation;

/// <summary>
/// O que o executor elevado viu ao agir, além do código de saída: a saída do pnputil, se o driver ficou no spooler e, quando o
/// pnputil devolve 3010, o motivo que o Windows escreveu no log. Só dados para o relatório: nada aqui muda o caminho da ação
/// (quem decide "resolvido" é a conferência, que relê o Windows).
/// </summary>
public sealed record ElevatedReport
{
    /// <summary>Limite do texto que vai ao relatório (a saída do pnputil e as linhas do log).</summary>
    public const int MaxTextLength = 4000;

    public int? PnpUtilExitCode { get; init; }
    public string? PnpUtilOutput { get; init; }
    public string? PnpUtilFailure { get; init; }
    public string? QueueDriver { get; init; }
    /// <summary>null = não foi possível ler os drivers do spooler.</summary>
    public bool? DriverInSpooler { get; init; }
    /// <summary>Só com 3010: o motivo traduzido e as linhas do log que o sustentam.</summary>
    public string? RebootCause { get; init; }
    public IReadOnlyList<string> SetupLogLines { get; init; } = [];
    /// <summary>Quem criou a fila que ficou (<see cref="QueueProvisioning"/>) e a frase que explica; null = não houve espera.</summary>
    public string? QueueOutcome { get; init; }
    public string? QueueDetail { get; init; }

    /// <summary>O texto que vai ao relatório (campo <c>executionOutput</c>), com no máximo <see cref="MaxTextLength"/> caracteres.</summary>
    public string ToText()
    {
        var text = new StringBuilder();
        if (PnpUtilFailure is not null) text.AppendLine($"pnputil: {PnpUtilFailure}");
        else if (PnpUtilExitCode is { } code) text.AppendLine($"pnputil: código de saída {code}.");

        if (QueueDriver is not null)
            text.AppendLine(DriverInSpooler switch
            {
                true => $"Driver '{QueueDriver}' registrado no spooler: sim.",
                false => $"Driver '{QueueDriver}' registrado no spooler: não.",
                null => $"Driver '{QueueDriver}' registrado no spooler: não foi possível ler."
            });

        if (QueueDetail is not null) text.AppendLine($"Fila: {QueueDetail}");

        if (RebootCause is not null)
        {
            text.AppendLine($"O pnputil devolveu 3010 (pede reinício). Motivo no log do Windows: {RebootCause}");
            foreach (var line in SetupLogLines) text.AppendLine($"  {line}");
        }

        if (!string.IsNullOrWhiteSpace(PnpUtilOutput))
        {
            text.AppendLine("Saída do pnputil:");
            text.AppendLine(PnpUtilOutput.Trim());
        }

        var all = text.ToString().TrimEnd();
        return all.Length <= MaxTextLength ? all : all[..(MaxTextLength - 1)] + "…";
    }
}

/// <summary>
/// O canal de volta do executor elevado para a janela. O executor grava <c>resultados\&lt;pedido&gt;.json</c> DENTRO da pasta
/// dele, que já é obrigatoriamente protegida (usuário comum lê, mas não escreve). Assim ninguém consegue preparar um atalho
/// para desviar a escrita do processo elevado. Antes de gravar, confere de novo que a pasta é protegida; se não for (modo de
/// desenvolvimento), não grava: a ação acontece igual, só sem o texto. O nome do arquivo é o identificador aleatório que a
/// janela mandou (<c>--pedido</c>), validado pelo protocolo.
/// </summary>
public static class ElevatedResultFile
{
    public const string FolderName = "resultados";
    private const long MaxFileBytes = 64 * 1024;
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(1);
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string PathFor(string baseDirectory, Guid requestId) =>
        Path.Combine(baseDirectory, FolderName, $"{requestId:N}.json");

    /// <summary>Grava (lado elevado). false = não gravou (pasta não protegida ou erro de disco); nunca lança.</summary>
    public static bool TryWrite(string baseDirectory, Guid requestId, ElevatedReport report, IAclReader acl)
    {
        try
        {
            var folder = Path.Combine(baseDirectory, FolderName);
            Directory.CreateDirectory(folder);
            if (!ExecutableTrust.CheckFolder(folder, acl).Trusted) return false;

            foreach (var old in Directory.EnumerateFiles(folder, "*.json"))
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(old) > KeepFor) File.Delete(old);

            var path = PathFor(baseDirectory, requestId);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(report, Options));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>Lê (lado da janela). null = não existe, grande demais ou estragado; nunca lança.</summary>
    public static ElevatedReport? TryRead(string baseDirectory, Guid requestId)
    {
        try
        {
            var file = new FileInfo(PathFor(baseDirectory, requestId));
            if (!file.Exists || file.Length > MaxFileBytes) return null;
            return JsonSerializer.Deserialize<ElevatedReport>(File.ReadAllText(file.FullName), Options);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (JsonException) { return null; }
    }
}
