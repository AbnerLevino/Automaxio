using System.Text.Json.Serialization;

namespace AutomationPlatform.Contracts;

/// <summary>
/// Algo que aconteceu durante um fluxo guiado, em forma que uma tela consegue desenhar
/// (cartões de impressora, etapas, causa). A narração em frases continua existindo; estes
/// eventos a complementam. Terminal e janela consomem os mesmos eventos.
/// </summary>
public abstract record GuidedEvent;

/// <summary>Uma frase de narração ("Vou olhar o serviço de impressão...").</summary>
public sealed record Narration(string Message) : GuidedEvent;

/// <summary>As impressoras que o Windows listou, para a tela mostrar os cartões.</summary>
public sealed record PrintersFound(IReadOnlyList<PrinterCard> Printers) : GuidedEvent;

/// <param name="IsVirtual">true = fila que não leva a um equipamento (PDF, XPS, fax).</param>
/// <param name="IsDefault">true = impressora padrão; null = o Windows não informou.</param>
/// <param name="StateText">O estado em linguagem de usuário ("pronta", "pausada", "offline"...).</param>
public sealed record PrinterCard(string Name, bool IsVirtual, bool? IsDefault, PrinterCardState State, string StateText);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PrinterCardState
{
    /// <summary>Ainda não se sabe, ou o Windows não informou.</summary>
    Unknown,
    /// <summary>Nada de errado nas verificações feitas (não prova que funciona).</summary>
    Ok,
    Problem
}

/// <summary>O driver de cada impressora física, como o Windows informa (só leitura; quem compara com o homologado é o painel).</summary>
public sealed record PrinterDriversFound(IReadOnlyList<PrinterDriverCard> Drivers) : GuidedEvent;

/// <param name="DriverName">Nome do driver da fila; null = o Windows não informou.</param>
/// <param name="DriverVersion">Versão do pacote do driver ("10.0.26100.1"); null = não foi possível ler.</param>
public sealed record PrinterDriverCard(string PrinterName, string? DriverName, string? DriverVersion, string? Manufacturer);

/// <summary>Uma impressora ganhou um novo estado depois do cruzamento das verificações.</summary>
public sealed record PrinterStateChanged(string Name, PrinterCardState State, string StateText) : GuidedEvent;

/// <param name="Total">Quantas verificações esta rodada terá (para a tela dizer "3 de 7" e saber quando terminou); 0 = não informado.</param>
public sealed record StepStarted(string Key, string Label, int Total = 0) : GuidedEvent;

/// <summary>
/// Para quem quer ver "como o Windows disse isso": o comando equivalente (só para ler; o programa NÃO o executa como texto)
/// e o que foi lido, em linhas.
/// </summary>
/// <param name="EquivalentCommand">O comando de PowerShell que faria a mesma leitura, de uma tabela fixa por verificação.</param>
/// <param name="ValueRead">O que a leitura trouxe, uma informação por linha; null = a verificação não trouxe detalhe.</param>
public sealed record StepDetail(string EquivalentCommand, string? ValueRead);

public sealed record StepFinished(string Key, string Label, CheckVerdict Verdict, string Summary, StepDetail? Detail = null) : GuidedEvent;

/// <summary>Quem resolve uma causa: o programa (com o ok do usuário), uma pessoa diante do equipamento ou o suporte.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CauseTreatment { Fix, Person, Support }

/// <param name="StepKey">A verificação onde essa causa aparece (a chave de <see cref="StepFinished"/>), para a tela ligar uma à outra.</param>
/// <param name="IsBlocking">false = só um aviso (pouco papel ou toner), que não explica por que nada sai.</param>
/// <param name="IsActive">true = a causa que o fluxo trata agora; as outras ficam para depois.</param>
public sealed record RankedCause(
    string Code, string Title, string Description, string? PrinterName, string? CandidateActionId,
    CauseTreatment Treatment, string StepKey, bool IsBlocking, bool IsActive);

/// <summary>
/// Todas as causas que o cruzamento achou nesta rodada, na ordem de quem bloqueia mais, com o tratamento de cada uma.
/// Vem uma vez a cada rodada de verificação (a lista vazia diz que nada sobrou). <see cref="CauseFound"/> continua sendo
/// só a principal.
/// </summary>
public sealed record CausesRanked(IReadOnlyList<RankedCause> Causes) : GuidedEvent;

/// <summary>Uma correção rodou (ainda sem conferência). A tela usa para distinguir "corrigido agora" de "resolvido agora".</summary>
public sealed record ActionApplied(string ActionId, string? PrinterName) : GuidedEvent;

/// <param name="CandidateActionId">Ação que resolveria a causa; null = só orientação ao usuário.</param>
public sealed record CauseFound(
    string Code, string Title, string Description, string Guidance, string? PrinterName, string? CandidateActionId)
    : GuidedEvent;

/// <summary>As verificações não acharam causa. Isso não prova que a impressão funciona.</summary>
public sealed record NoCauseFound(string Message) : GuidedEvent;

/// <summary>Uma correção foi tentada (ou recusada); o registro traz o resultado verificado.</summary>
public sealed record ActionFinished(ActionRecord Record) : GuidedEvent;

/// <summary>O fim do fluxo, com a conclusão e em que ela se baseia.</summary>
public sealed record FlowClosed(FlowClosing Closing) : GuidedEvent;

/// <summary>Como o fluxo terminou do ponto de vista do problema do usuário.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FlowResult
{
    Resolved,
    NotResolved,
    /// <summary>Não há como afirmar nada (nenhuma causa achada, ou nada a verificar).</summary>
    Inconclusive,
    /// <summary>O usuário parou o fluxo. Nada mais foi alterado.</summary>
    Cancelled,
    /// <summary>O atendimento ficou sem resposta do usuário por tempo demais e foi encerrado no meio.</summary>
    Abandoned
}

/// <summary>Em que se baseia a conclusão: na resposta do usuário ou na leitura objetiva do sistema.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClosingBasis
{
    /// <summary>O fluxo terminou sem chegar a perguntar nem verificar.</summary>
    None,
    UserAnswer,
    ObjectiveVerification
}

public sealed record FlowClosing(FlowResult Result, ClosingBasis Basis, string Message);

/// <summary>Executa uma ação do começo ao fim (pré-condição, confirmação, execução, verificação). O pipeline a implementa.</summary>
public interface IActionRunner
{
    Task<ActionRecord> RunAsync(
        IRemediationAction action, ActionTarget target, IConfirmation confirmation, CancellationToken cancellationToken = default);
}

/// <summary>A lista fixa de ações conhecidas, por id. Quem não está na lista não executa.</summary>
public interface IActionCatalog
{
    IRemediationAction? Find(string actionId);
}

/// <summary>
/// O que o usuário diz ao fim do atendimento. Tudo opcional: quem não avalia nem comenta fica com campos nulos.
/// Use <see cref="Create"/> para normalizar o que vem da tela.
/// </summary>
/// <param name="Rating">Nota de 1 a 5; null = não avaliou.</param>
/// <param name="Comment">Comentário livre, sem espaços nas pontas e com no máximo <see cref="MaxCommentLength"/> letras; null = não comentou.</param>
public sealed record ServiceFeedback(int? Rating, string? Comment)
{
    public const int MaxCommentLength = 500;

    public static ServiceFeedback Create(int? rating, string? comment)
    {
        var text = comment?.Trim();
        if (string.IsNullOrEmpty(text)) text = null;
        else if (text.Length > MaxCommentLength) text = text[..MaxCommentLength];
        return new ServiceFeedback(rating is >= 1 and <= 5 ? rating : null, text);
    }

    public bool IsEmpty => Rating is null && Comment is null;
}

/// <summary>
/// Para onde vai o relatório quando o atendimento termina. Hoje é só memória; depois pode ser uma pasta de
/// rede, e-mail ou o USE (por mecanismo oficial), sem mudar quem produz o relatório.
/// </summary>
public interface IReportSink
{
    Task SubmitAsync(DiagnosticReport report, CancellationToken cancellationToken);
}

/// <summary>
/// Uma observação técnica das verificações ("Vou perguntar ao Windows o estado de cada fila..."). Serve ao terminal,
/// ao registro e ao suporte; a tela do usuário NÃO a mostra, porque tem a própria linguagem simples.
/// </summary>
public sealed record TechnicalNote(string Message) : GuidedEvent;

/// <summary>
/// Um fato medido sobre a conexão de uma impressora (ex.: o modelo que o USB mostra e de onde veio). Vai para a linha do
/// tempo do relatório como observação técnica com dados (<c>type = connection-check</c>) e, pelo <paramref name="Card"/>,
/// para um cartão à vista no quadro (não só no "Ver mais" da verificação).
/// </summary>
public sealed record ConnectionChecked(string Message, IReadOnlyDictionary<string, string> Data, ConnectionCard? Card = null) : GuidedEvent;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ConnectionTone
{
    /// <summary>O modelo veio do equipamento (ID da impressora ou VID/PID).</summary>
    Confirmed,
    /// <summary>Há algo a conferir (ex.: a fila usa o driver de outro modelo).</summary>
    Warning,
    /// <summary>Não se sabe o modelo, ou só se sabe pelo nome do driver.</summary>
    Unknown
}

/// <summary>O que o cartão do quadro diz de uma impressora ligada por USB, já em palavras para ler.</summary>
/// <param name="Headline">O modelo ("ARGOX OS-214 plus PP") ou "Modelo não identificado".</param>
/// <param name="Source">De onde veio, ou por que não deu para identificar.</param>
/// <param name="Note">Cuidado a ter com o que foi dito (texto cortado, driver de outro modelo); null = nenhum.</param>
public sealed record ConnectionCard(string PrinterName, string? Port, string Tag, string Headline, string Source, string? Note, ConnectionTone Tone);
