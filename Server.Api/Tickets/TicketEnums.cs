using System.Text.Json.Serialization;

namespace AutomationPlatform.Server.Api.Tickets;

/// <summary>O que a automação concluiu no atendimento (vem do relatório, nunca muda depois).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AutomationResult
{
    Resolved,
    NotResolved,
    Inconclusive,
    /// <summary>O usuário parou o atendimento.</summary>
    CancelledByUser,
    /// <summary>O atendimento ficou sem resposta e foi encerrado no meio.</summary>
    Abandoned,
    /// <summary>A execução falhou (erro, tempo limite, falta de permissão).</summary>
    Failed
}

/// <summary>Em que pé o chamado está no suporte (é do painel: muda com o trabalho dos técnicos).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SupportStatus
{
    AwaitingSupport,
    InProgress,
    ClosedBySupport,
    /// <summary>A automação resolveu: ninguém do suporte precisa agir.</summary>
    ClosedAutomatically,
    /// <summary>O usuário desistiu: fica registrado, fora da fila.</summary>
    CancelledByUser
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SupportEventKind
{
    Assigned,
    Note,
    Closed,
    Reopened
}
