namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// O comando de PowerShell que faria o mesmo que cada correção, para a tela mostrar "o que eu fiz" a quem entende de comando.
/// Tabela fixa e só para ler: o programa NUNCA executa este texto (a correção roda pela ação do catálogo, com confirmação).
/// </summary>
public static class EquivalentCommands
{
    /// <summary>O comando equivalente da ação; null = a ação não tem um equivalente simples.</summary>
    public static string? For(string actionId, string? printerName) => actionId switch
    {
        PrinterActionIds.RestartSpooler => "Restart-Service -Name Spooler",
        PrinterActionIds.ResumePrinter when printerName is not null => OnPrinter(printerName, "Resume"),
        PrinterActionIds.PrintTestPage when printerName is not null =>
            $"\"{TestPageContent.DocumentName}\" | Out-Printer -Name '{printerName.Replace("'", "''")}'",
        _ => null
    };

    private static string OnPrinter(string printerName, string method) =>
        $"Get-CimInstance Win32_Printer -Filter \"Name='{Escape(printerName)}'\" | Invoke-CimMethod -MethodName {method}";

    /// <summary>Nome de fila dentro de aspas duplas do PowerShell e de aspas simples do filtro: nenhum caractere do nome vira comando.</summary>
    private static string Escape(string name) =>
        name.Replace("`", "``").Replace("\"", "`\"").Replace("$", "`$").Replace("'", "''");
}
