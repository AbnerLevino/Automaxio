using System.Text.Json.Serialization;

namespace AutomationPlatform.Contracts;

/// <summary>
/// De onde o relatório veio. Quem preenche é o programa instalado (a janela), não o diagnóstico: o núcleo não sabe
/// em que máquina está. Sem usuário do Windows e sem documento do cliente: só o necessário para o suporte achar a máquina.
/// </summary>
/// <param name="ClientCode">Código do cliente configurado na instalação.</param>
/// <param name="MachineName">Nome do computador.</param>
/// <param name="AppVersion">Versão do programa que gerou o relatório.</param>
/// <param name="IsDemo">true = gerado em modo demonstração (dados falsos).</param>
public sealed record ReportOrigin(string ClientCode, string MachineName, string AppVersion, bool IsDemo);

/// <summary>O tipo de um item da linha do tempo do atendimento.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TimelineKind
{
    Narration,
    /// <summary>Observação técnica das verificações; o usuário não a vê, o suporte sim.</summary>
    TechnicalNote,
    StepStarted,
    StepFinished,
    PrintersFound,
    PrinterStateChanged,
    /// <summary>O driver de uma impressora física (nome, versão, fabricante), um item por impressora.</summary>
    DriverFound,
    /// <summary>Uma pergunta feita ao usuário.</summary>
    Question,
    /// <summary>O que o usuário respondeu à pergunta anterior.</summary>
    Answer,
    CauseFound,
    NoCauseFound,
    Action,
    Closing,
    Feedback,
    /// <summary>O atendimento parou antes do fim (falta de resposta, por exemplo).</summary>
    Interrupted
}

/// <summary>
/// Um acontecimento do atendimento, na ordem em que aconteceu. <see cref="Text"/> é legível por uma pessoa;
/// <see cref="Data"/> traz os mesmos fatos em forma que um programa (o painel) consegue filtrar.
/// </summary>
public sealed record TimelineEntry(
    DateTimeOffset AtUtc, TimelineKind Kind, string Text, IReadOnlyDictionary<string, string>? Data = null);
