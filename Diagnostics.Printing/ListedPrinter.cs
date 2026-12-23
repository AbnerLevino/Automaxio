using AutomationPlatform.Diagnostics.Printing.Identification;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// Uma fila como aparece na escolha "quais impressoras analisar?", ANTES das verificações: só o que identifica a fila
/// (nome, porta e, se for USB, o modelo que o USB mostra). Nada aqui diz se a impressora está funcionando.
/// <para>Quando <see cref="Orphan"/> não é null, isto NÃO é uma fila — é um equipamento USB identificado para o qual
/// nenhuma fila existe ainda (ver <see cref="OrphanUsbDevice"/>); <see cref="Name"/> é sintético, só para a pessoa
/// escolher e para o <c>CauseAnalyzer</c> não confundir com uma fila de verdade.</para>
/// </summary>
/// <param name="Identification">Quando a fila é USB ou serial: o que se sabe do modelo; null = não é (rede, virtual, sem porta).</param>
/// <param name="Orphan">Quando não é null: não existe fila, isto é só um equipamento USB identificado.</param>
public sealed record ListedPrinter(
    string Name, string? PortName, bool IsVirtual, bool IsDefault, PrinterIdentification? Identification,
    OrphanUsbDevice? Orphan = null)
{
    /// <summary>O texto da opção: o nome da fila e o que a identifica, para a pessoa reconhecer a impressora dela.</summary>
    public string Label => Orphan is { } o
        ? $"{Name} — porta {o.PortName} · sem fila instalada"
        : IsVirtual ? $"{Name} (virtual)" : $"{Name} — {Detail()}";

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

    /// <summary>Uma opção para quem não tem fila nenhuma: só o que o USB mostra. <see cref="Name"/> é sintético.</summary>
    public static ListedPrinter ForOrphan(OrphanUsbDevice orphan)
    {
        var name = orphan.Identified
            ? $"{orphan.ModelText} (sem fila, porta {orphan.PortName})"
            : $"Impressora não identificada (sem fila, porta {orphan.PortName})";
        return new ListedPrinter(name, orphan.PortName, false, false, null, orphan);
    }
}
