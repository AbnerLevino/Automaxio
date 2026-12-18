using System.Text;
using AutomationPlatform.Server.Api.Analysis;

namespace AutomationPlatform.Server.Api.Tickets;

/// <summary>
/// A lista de atendimentos em CSV para abrir no Excel. Separador ";" (o do Excel em português) e BOM UTF-8 (para os
/// acentos). Fica de fora tudo que pode ter texto livre ou dado pessoal: comentário do usuário e resumo.
/// </summary>
public static class CsvExport
{
    public const string ContentType = "text/csv; charset=utf-8";
    private const char Separator = ';';

    private static readonly string[] Header =
        ["Número", "Início", "Cliente", "Máquina", "Impressora", "Causa", "Destino", "Nota", "Passos", "Perguntas", "Duração (s)", "Demonstração"];

    private static readonly Dictionary<Destination, string> DestinationText = new()
    {
        [Destination.ResolvedByAutomation] = "Resolvido pela automação",
        [Destination.ForwardedToSupport] = "Encaminhado ao suporte",
        [Destination.CancelledByUser] = "Cancelado pelo usuário",
        [Destination.Abandoned] = "Abandonado",
        [Destination.Failed] = "Falhou"
    };

    public static byte[] Build(IEnumerable<TicketListItem> items)
    {
        var text = new StringBuilder();
        text.Append(string.Join(Separator, Header)).Append("\r\n");
        foreach (var t in items)
        {
            string[] row =
            [
                t.Number.ToString(),
                TimeZoneInfo.ConvertTime(t.StartedAtUtc, TimeZoneInfo.Local).ToString("dd/MM/yyyy HH:mm"),
                t.ClientName, t.MachineName, t.PrinterName ?? "", t.CauseTitle ?? "",
                DestinationText[t.Destination],
                t.Rating?.ToString() ?? "",
                t.Journey.Steps.ToString(), t.Journey.Questions.ToString(),
                t.Journey.Seconds is { } s ? Math.Round(s).ToString("0") : "",
                t.IsDemo ? "sim" : "não"
            ];
            text.Append(string.Join(Separator, row.Select(Field))).Append("\r\n");
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    /// <summary>
    /// Um campo seguro. Aspas quando tem separador, aspas ou quebra de linha. E, contra "injeção de fórmula": o Excel
    /// executa um texto que começa com = + - @ (o nome da máquina vem do computador do cliente), então ele ganha um apóstrofo na frente.
    /// </summary>
    public static string Field(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return value.IndexOfAny([Separator, '"', '\r', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
