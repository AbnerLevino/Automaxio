using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Identification;

/// <summary>De onde veio a identificação do modelo, da mais confiável para a menos.</summary>
public enum IdentificationSource
{
    /// <summary>O ID que a própria impressora envia (IEEE 1284, MFG/MDL), como o Windows o grava em USBPRINT\...</summary>
    Ieee1284,
    /// <summary>O VID/PID do USB, traduzido pela tabela (<c>usb-ids.json</c>).</summary>
    UsbVidPid,
    /// <summary>O nome do driver da fila. Não vem do equipamento: é o que alguém instalou.</summary>
    QueueDriver
}

public enum IdentificationStatus
{
    /// <summary>Há um modelo, e <see cref="PrinterIdentification.Source"/> diz de onde veio.</summary>
    Identified,
    /// <summary>A fila está ligada a um USB presente, mas nenhuma das três fontes deu um modelo.</summary>
    NotIdentified,
    /// <summary>O Windows conhece o dispositivo da porta, mas ele não está conectado agora.</summary>
    Disconnected,
    /// <summary>Não achei dispositivo USB de impressão com a porta da fila: não dá para ligar com segurança.</summary>
    NotLinked,
    /// <summary>Mais de um dispositivo presente na mesma porta: não dá para escolher.</summary>
    Ambiguous,
    /// <summary>Porta COM (conversor USB-serial?): o VID/PID seria do chip, não da impressora.</summary>
    SerialBridge
}

/// <summary>
/// O que se sabe sobre o modelo da impressora de UMA fila. Nunca é um palpite: ou há uma fonte, ou há um motivo
/// para não ter identificado.
/// </summary>
/// <param name="Manufacturer">Só quando a fonte separa fabricante de modelo (a tabela); o ID do Windows vem junto, sem separador.</param>
/// <param name="Model">O texto do modelo, como veio da fonte.</param>
/// <param name="CatalogId">Id do modelo homologado, só quando a tabela de VID/PID traz a ligação.</param>
/// <param name="TextMayBeCut">true = o texto do ID tem o tamanho máximo que o Windows grava (20): pode estar incompleto.</param>
/// <param name="ErrorCode">Código do dispositivo no Gerenciador de Dispositivos; null = não informado.</param>
/// <param name="QueueDriver">O driver da fila, quando serviu de comparação ou de fonte.</param>
/// <param name="QueueDisagrees">true = a fila diz um modelo e o USB mostra outro.</param>
public sealed record PrinterIdentification(
    string PrinterName, string? PortName, IdentificationStatus Status,
    IdentificationSource? Source = null, string? Manufacturer = null, string? Model = null, string? CatalogId = null,
    bool TextMayBeCut = false, string? UsbVid = null, string? UsbPid = null, int? ErrorCode = null,
    string? QueueDriver = null, bool QueueDisagrees = false)
{
    public string SourceLabel => Source switch
    {
        IdentificationSource.Ieee1284 => "ID que a própria impressora envia (IEEE 1284)",
        IdentificationSource.UsbVidPid => "VID/PID do USB, pela tabela",
        IdentificationSource.QueueDriver => "nome do driver da fila (não confirmado pelo USB)",
        _ => "nenhuma fonte"
    };

    public string ModelText => string.Join(" ", new[] { Manufacturer, Model }.Where(s => !string.IsNullOrWhiteSpace(s)));

    /// <summary>
    /// O cartão do quadro: o modelo (ou "não identificado") à vista, de onde veio e o cuidado a ter. As mesmas palavras do
    /// <see cref="Describe"/>, mas partidas para a tela poder dar peso diferente a cada parte.
    /// </summary>
    public ConnectionCard ToCard()
    {
        if (Status != IdentificationStatus.Identified)
            return new(PrinterName, PortName, "Não identificado", "Modelo não identificado", WhyNot(), null, ConnectionTone.Unknown);

        var note = new List<string>();
        if (TextMayBeCut) note.Add("O Windows corta este texto em 20 caracteres: o nome pode estar incompleto.");
        if (QueueDisagrees) note.Add($"A fila usa o driver \"{QueueDriver}\", que não parece ser deste modelo. Confira.");

        if (Source == IdentificationSource.QueueDriver)
            return new(PrinterName, PortName, "Só pelo nome do driver", ModelText,
                "Não consegui identificar o modelo pelo USB; este é o nome do driver da fila.", null, ConnectionTone.Unknown);

        return new(PrinterName, PortName, QueueDisagrees ? "Confira o driver" : "Lido do USB", ModelText,
            $"Identificado pelo {SourceLabel}.", note.Count == 0 ? null : string.Join(" ", note),
            QueueDisagrees ? ConnectionTone.Warning : ConnectionTone.Confirmed);
    }

    private string WhyNot() => Status switch
    {
        IdentificationStatus.NotIdentified => "Não consegui identificar o modelo pelo USB.",
        IdentificationStatus.Disconnected => "O Windows conhece o dispositivo, mas ele não está conectado agora.",
        IdentificationStatus.NotLinked => "Não achei um dispositivo USB de impressão nessa porta; não consegui ligar a fila ao equipamento.",
        IdentificationStatus.Ambiguous => "Há mais de um dispositivo presente nessa porta; não escolhi nenhum.",
        IdentificationStatus.SerialBridge => "A porta é serial (COM), possivelmente um conversor USB-serial: o VID/PID seria do chip, não da impressora.",
        _ => ""
    };

    /// <summary>Uma linha para a tela e para o relatório: diz o que achou e de onde, ou por que não identificou.</summary>
    public string Describe()
    {
        var where = $"'{PrinterName}' (porta {PortName})";
        switch (Status)
        {
            case IdentificationStatus.Identified:
                var cut = TextMayBeCut ? " O Windows corta esse texto em 20 caracteres: o nome pode estar incompleto." : "";
                var viaDriver = Source == IdentificationSource.QueueDriver ? " Não consegui identificar o modelo pelo USB." : "";
                var catalog = CatalogId is null ? "" : $" Modelo homologado: {CatalogId}.";
                var disagree = QueueDisagrees ? $" ATENÇÃO: a fila usa o driver '{QueueDriver}', que não parece ser deste modelo." : "";
                return $"{where}: modelo \"{ModelText}\", identificado por: {SourceLabel}.{cut}{viaDriver}{catalog}{disagree}";
            case IdentificationStatus.NotIdentified:
                return $"{where}: não consegui identificar o modelo pelo USB.";
            case IdentificationStatus.Disconnected:
                return $"{where}: o Windows conhece o dispositivo, mas ele não está conectado agora" +
                       (ErrorCode is { } c and not 0 ? $" (código {c})." : ".") + " Não identifiquei o modelo.";
            case IdentificationStatus.NotLinked:
                return $"{where}: não achei um dispositivo USB de impressão nessa porta; não consegui ligar a fila ao equipamento, então não identifiquei o modelo.";
            case IdentificationStatus.Ambiguous:
                return $"{where}: há mais de um dispositivo presente nessa porta; não escolhi nenhum, então não identifiquei o modelo.";
            case IdentificationStatus.SerialBridge:
                return $"{where}: a porta é serial (COM), possivelmente um conversor USB-serial; o VID/PID seria do chip, não da impressora. Não identificada.";
            default:
                return where;
        }
    }
}

/// <summary>
/// Um dispositivo USB de impressora presente e SAUDÁVEL (o driver genérico "USB Printing Support" do Windows
/// ligou sem erro — por isso não aparece em <see cref="UsbProblemDeviceInfo"/>), mas para o qual NÃO existe
/// nenhuma fila (<c>Win32_Printer</c>). Diferente de <see cref="PrinterIdentification"/>: aqui nunca houve fila
/// para comparar, então não há driver de fila nem "a fila discorda" — só o que o próprio USB mostra.
/// </summary>
/// <param name="PortName">A porta do dispositivo (ex.: USB002).</param>
/// <param name="Identified">true = o IEEE 1284 ou o VID/PID (pela tabela) deram um modelo.</param>
public sealed record OrphanUsbDevice(
    string PortName, bool Identified, IdentificationSource? Source = null,
    string? Manufacturer = null, string? Model = null, string? CatalogId = null, bool TextMayBeCut = false,
    string? UsbVid = null, string? UsbPid = null)
{
    public string ModelText => string.Join(" ", new[] { Manufacturer, Model }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public string SourceLabel => Source switch
    {
        IdentificationSource.Ieee1284 => "ID que a própria impressora envia (IEEE 1284)",
        IdentificationSource.UsbVidPid => "VID/PID do USB, pela tabela",
        _ => "nenhuma fonte"
    };

    /// <summary>O cartão do quadro: mesma forma do <see cref="ConnectionCard"/> das filas, avisando que não existe fila.</summary>
    public ConnectionCard ToCard() => Identified
        ? new("Sem fila instalada", PortName, "Identificado, sem driver", ModelText,
            $"Identificado pelo {SourceLabel}.",
            TextMayBeCut ? "O Windows corta este texto em 20 caracteres: o nome pode estar incompleto." : null,
            ConnectionTone.Warning)
        : new("Sem fila instalada", PortName, "Não identificado", "Modelo não identificado",
            "Não consegui identificar o modelo pelo USB.", null, ConnectionTone.Unknown);

    /// <summary>Uma linha para a tela e para o relatório.</summary>
    public string Describe() => Identified
        ? $"Porta {PortName}: modelo \"{ModelText}\" identificado por {SourceLabel}, sem fila instalada para este equipamento."
        : $"Porta {PortName}: equipamento USB de impressora presente, sem fila instalada; não consegui identificar o modelo pelo USB.";
}

/// <summary>O resultado da identificação: uma entrada por fila USB/serial, os USB de impressora presentes mas com erro, e os
/// identificados mas sem fila nenhuma (órfãos).</summary>
/// <param name="ProblemDevices">USB presentes, da classe impressora, com código de erro (ex.: 28 = sem driver).</param>
/// <param name="Orphans">USB presentes, saudáveis, sem fila instalada para eles (ver <see cref="OrphanUsbDevice"/>).</param>
public sealed record UsbIdentificationFacts(
    IReadOnlyList<PrinterIdentification> Printers, IReadOnlyList<UsbProblemDeviceInfo> ProblemDevices,
    IReadOnlyList<OrphanUsbDevice> Orphans);
