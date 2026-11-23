using AutomationPlatform.Server.Api.Catalog;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Api.Data;

/// <summary>
/// Um chamado: um atendimento da automação recebido de uma máquina. Guarda o relatório INTEIRO (a prova, sem perder
/// campo) e, ao lado, as colunas que a lista precisa para filtrar sem abrir o JSON.
/// Datas em UTC (<see cref="DateTime"/>, porque o SQLite não compara <see cref="DateTimeOffset"/> nas consultas).
/// </summary>
public sealed class Ticket
{
    /// <summary>O número do chamado (#1, #2...), sequencial, dado pelo banco.</summary>
    public int Id { get; set; }

    public Guid ReportId { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime CompletedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public required string ClientCode { get; set; }
    public required string MachineName { get; set; }
    public string? AppVersion { get; set; }
    public bool IsDemo { get; set; }

    public string? PrinterName { get; set; }

    // O driver que a automação leu para a impressora do chamado (fato da máquina, nunca muda)...
    public string? DriverName { get; set; }
    public string? DriverVersion { get; set; }
    public string? DriverManufacturer { get; set; }

    // ...e o que o catálogo de homologadas concluiu (recalculado quando o catálogo muda).
    public string? PrinterBrand { get; set; }
    public string? PrinterModel { get; set; }
    public PrinterCategory? PrinterCategory { get; set; }
    public bool OnlySantaCatarina { get; set; }
    public string? ApprovedDriverVersion { get; set; }
    public DriverStatus DriverStatus { get; set; }

    public string? CauseCode { get; set; }
    public string? CauseTitle { get; set; }

    public AutomationResult AutomationResult { get; set; }
    public SupportStatus SupportStatus { get; set; }
    public string? AssignedTo { get; set; }
    public int? Rating { get; set; }

    /// <summary>A frase de fechamento do atendimento (o que a lista mostra).</summary>
    public required string Summary { get; set; }

    public required string SchemaVersion { get; set; }
    public required string ReportJson { get; set; }

    public List<SupportEvent> Events { get; set; } = [];
}

/// <summary>Uma ação de um técnico sobre o chamado: assumiu, anotou, encerrou, reabriu.</summary>
public sealed class SupportEvent
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public DateTime AtUtc { get; set; }
    public required string Technician { get; set; }
    public SupportEventKind Kind { get; set; }
    public string? Text { get; set; }
}

/// <summary>
/// Um cliente autorizado a enviar relatórios. A chave é guardada como HASH (como se faz com senha): quem copiar o
/// arquivo do banco não leva as chaves. Vem da configuração do servidor e é sincronizada ao iniciar.
/// </summary>
public sealed class Client
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string KeyHash { get; set; }
    /// <summary>false = saiu da configuração: não envia mais, mas os chamados antigos continuam apontando para ele.</summary>
    public bool Active { get; set; } = true;
}
