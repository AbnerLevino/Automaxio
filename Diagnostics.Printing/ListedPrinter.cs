using AutomationPlatform.Diagnostics.Printing.Identification;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// Uma fila como aparece na escolha "quais impressoras analisar?", ANTES das verificações: só o que identifica a fila
/// (nome, porta e, se for USB, o modelo que o USB mostra). Nada aqui diz se a impressora está funcionando.
/// </summary>
/// <param name="Identification">Quando a fila é USB ou serial: o que se sabe do modelo; null = não é (rede, virtual, sem porta).</param>
public sealed record ListedPrinter(string Name, string? PortName, bool IsVirtual, bool IsDefault, PrinterIdentification? Identification)
{
    /// <summary>O texto da opção: o nome da fila e o que a identifica, para a pessoa reconhecer a impressora dela.</summary>
    public string Label => IsVirtual ? $"{Name} (virtual)" : $"{Name} — {Detail()}";

    private string Detail()
    {
        var port = string.IsNullOrWhiteSpace(PortName) ? "sem porta" : $"porta {PortName}";
        return Identification switch
        {
            { Status: IdentificationStatus.Identified, Source: IdentificationSource.Ieee1284 or IdentificationSource.UsbVidPid } i =>
                $"{port} · modelo {i.ModelText}",
            { Status: IdentificationStatus.Disconnected } => $"{port} · desconectada",
            { Status: IdentificationStatus.SerialBridge } => $"{port} · serial",
            { } => $"{port} · modelo não identificado",
            null => port
        };
    }
}
