namespace AutomationPlatform.Diagnostics.Printing.Drivers;

/// <summary>
/// O nome da fila que o Automaxion cria quando o Windows não criou nenhuma. Regra pura. É o nome do driver do catálogo (o
/// mesmo que o Windows daria); se já existir uma fila com esse nome em outra porta, acrescenta a porta ("… (USB002)").
/// null = os dois nomes já existem: não cria, para nunca mexer numa fila que não é a do equipamento.
/// </summary>
public static class QueueNaming
{
    public static string? ForNewQueue(IReadOnlyList<PrinterStateInfo> queues, string driverName, string port)
    {
        bool Taken(string name) => queues.Any(q => string.Equals(q.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));

        if (!Taken(driverName)) return driverName;
        var withPort = $"{driverName} ({port})";
        return Taken(withPort) ? null : withPort;
    }
}
