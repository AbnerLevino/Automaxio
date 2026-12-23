using System.Globalization;
using System.Text.RegularExpressions;

namespace AutomationPlatform.Diagnostics.Printing.Drivers;

/// <summary>
/// O que o log de instalação de dispositivos do Windows (<c>%windir%\INF\setupapi.dev.log</c>) diz sobre UMA instalação.
/// Regra pura: recebe o texto do log. Serve para o caso em que o pnputil devolve 3010 ("instalou, mas pede reinício"): o
/// código sozinho não diz por quê, e a investigação de 2026-12-23 mostrou que o motivo fica escrito no log (as 9
/// instalações e remoções da Argox nesta máquina terminaram SUCCESS, sem reinício; os pedidos de reinício reais vieram de
/// outros aparelhos, cada um com a causa registrada).
/// </summary>
public static class SetupLogSection
{
    private const int MaxLines = 40;

    private static readonly Regex SectionStart = new(@"^>>>\s+Section start (\d{4}/\d{2}/\d{2} \d{2}:\d{2}:\d{2}\.\d{3})", RegexOptions.Compiled);
    private static readonly Regex Relevant = new(
        @"reboot|NEEDRESTART|NEED_RESTART|veto|in use|Exit status", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex TrailingTime = new(@"\s+\d{2}:\d{2}:\d{2}\.\d{3}$", RegexOptions.Compiled);

    /// <summary>
    /// As linhas que falam de reinício, de aparelho em uso ou do resultado, na ÚLTIMA seção do log que instalou este .inf e
    /// começou a partir de <paramref name="startedLocal"/> (hora local, como o log grava; 5 s de folga). Vazio = a seção não foi
    /// achada ou não diz nada disso.
    /// </summary>
    public static IReadOnlyList<string> RebootLines(string log, string infPath, DateTime startedLocal)
    {
        var lines = log.ReplaceLineEndings("\n").Split('\n');
        var fileName = Path.GetFileName(infPath);
        List<string>? best = null;

        for (var i = 0; i < lines.Length; i++)
        {
            var match = SectionStart.Match(lines[i]);
            if (!match.Success) continue;
            if (!DateTime.TryParseExact(match.Groups[1].Value, "yyyy/MM/dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                || start < startedLocal.AddSeconds(-5)) continue;

            // O cabeçalho ">>>  [Driver Install ... - caminho\argox.inf]" vem na linha de cima; a linha "cmd:" logo abaixo.
            var header = i > 0 ? lines[i - 1] : "";
            var end = i + 1;
            while (end < lines.Length && !lines[end].StartsWith(">>>  [", StringComparison.Ordinal)) end++;
            var section = lines[i..end];
            var isOurs = Mentions(header, infPath, fileName) || section.Take(3).Any(l => Mentions(l, infPath, fileName));
            if (!isOurs) continue;

            best = section.Where(l => Relevant.IsMatch(l)).Select(l => TrailingTime.Replace(l.Trim(), "")).Take(MaxLines).ToList();
        }
        return best ?? [];
    }

    private static bool Mentions(string line, string infPath, string fileName) =>
        line.Contains(infPath, StringComparison.OrdinalIgnoreCase)
        || (line.Contains("cmd:", StringComparison.Ordinal) && line.Contains(fileName, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Por que o Windows pediu reinício, segundo as linhas do log. Cada caso tem a frase que o Windows escreve.</summary>
public enum RebootCause
{
    /// <summary>"Query remove failed ... CR_REMOVE_VETOED" / "vetoed by": um programa usava o aparelho e recusou o "desliga e religa".</summary>
    DeviceInUse,
    /// <summary>"... is missing or in use by ...": arquivos do driver estavam em uso (o spooler com uma versão carregada).</summary>
    FilesInUse,
    /// <summary>"CM_PROB_NEED_RESTART" (problema 0x0e): o aparelho ficou marcado como "precisa reiniciar".</summary>
    DeviceNeedsRestart,
    /// <summary>"Driver requested reboot" / "Reboot Required": o próprio pacote declara que precisa de reinício.</summary>
    PackageRequested,
    /// <summary>Nenhuma das frases conhecidas: o log não diz o motivo.</summary>
    NotStated
}

public static class RebootReasons
{
    /// <summary>O motivo mais específico primeiro: "em uso" explica um pedido de reinício; "o pacote pediu" é o mais genérico.</summary>
    public static (RebootCause Cause, string Text) Classify(IReadOnlyList<string> lines)
    {
        bool Has(string text) => lines.Any(l => l.Contains(text, StringComparison.OrdinalIgnoreCase));

        if (Has("CR_REMOVE_VETOED") || Has("vetoed by"))
            return (RebootCause.DeviceInUse,
                "um programa estava usando a impressora durante a instalação e o Windows não conseguiu reiniciar o aparelho por software.");
        if (Has("in use by"))
            return (RebootCause.FilesInUse,
                "arquivos do driver estavam em uso (o serviço de impressão estava com uma versão do driver aberta).");
        if (Has("CM_PROB_NEED_RESTART"))
            return (RebootCause.DeviceNeedsRestart, "o Windows marcou o aparelho como \"precisa reiniciar\" (problema 0x0e).");
        if (Has("Driver requested reboot") || Has("Reboot Required"))
            return (RebootCause.PackageRequested, "o próprio pacote do driver declara que precisa de reinício.");
        return (RebootCause.NotStated, "o Windows pediu reinício sem dizer o motivo no log de instalação.");
    }
}

/// <summary>Se o spooler tem o driver da fila na lista dele (o que aparece em "Propriedades do servidor de impressão → Drivers").</summary>
public static class DriverRegistration
{
    /// <summary>null = não foi possível ler (nunca vira "não está").</summary>
    public static bool? IsRegistered(SourceResult<PrinterDriverInfo> drivers, string driverName) =>
        drivers.IsConsulted
            ? drivers.Items.Any(d => string.Equals(d.Name?.Trim(), driverName, StringComparison.OrdinalIgnoreCase))
            : null;
}
