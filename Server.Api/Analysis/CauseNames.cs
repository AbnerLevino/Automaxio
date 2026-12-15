namespace AutomationPlatform.Server.Api.Analysis;

/// <summary>
/// Um nome para cada causa conhecida, que não depende da impressora. O título que o relatório grava é uma frase com o
/// nome da fila ("A fila 'Elgin I9' está pausada"), boa para o usuário e ruim para somar atendimentos de máquinas diferentes.
/// Os códigos são os de <c>CauseCodes</c> (Diagnostics.Printing), que o servidor não referencia de propósito.
/// Código que não está aqui mantém o título que o relatório trouxe.
/// </summary>
public static class CauseNames
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["SPOOLER_NOT_RUNNING"] = "Serviço de impressão parado",
        ["PRINTER_PAUSED"] = "Impressora pausada",
        ["PRINTER_OFFLINE"] = "Impressora offline",
        ["PRINTER_NO_PORT"] = "Fila sem porta configurada",
        ["DEVICE_ERROR"] = "Erro no dispositivo (reportado pelo Windows)",
        ["EQUIPMENT_ERROR"] = "Erro no equipamento (papel, tampa, etc.)",
        ["STUCK_JOBS"] = "Trabalhos presos na fila",
        ["DEFAULT_IS_VIRTUAL"] = "Impressora padrão é virtual",
        ["NO_DEFAULT_PRINTER"] = "Nenhuma impressora padrão",
        ["EQUIPMENT_WARNING"] = "Aviso do equipamento (pouco toner, etc.)"
    };

    public static string? For(string code) => Known.GetValueOrDefault(code);
}
