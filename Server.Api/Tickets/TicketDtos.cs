using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Analysis;
using AutomationPlatform.Server.Api.Catalog;

namespace AutomationPlatform.Server.Api.Tickets;

// O que a API devolve e recebe. São "DTOs" (como no Spring): a forma pública dos dados, separada das entidades do banco.

/// <summary>Uma linha da lista de chamados.</summary>
public sealed record TicketListItem(
    int Number,
    DateTimeOffset ReceivedAtUtc,
    DateTimeOffset StartedAtUtc,
    string ClientCode,
    string ClientName,
    string MachineName,
    bool IsDemo,
    string? PrinterName,
    /// <summary>Modelo homologado reconhecido pelo catálogo; null = não identificado.</summary>
    string? PrinterBrand,
    string? PrinterModel,
    PrinterCategory? PrinterCategory,
    bool OnlySantaCatarina,
    string? DriverName,
    string? DriverVersion,
    string? DriverManufacturer,
    string? ApprovedDriverVersion,
    DriverStatus DriverStatus,
    string? CauseCode,
    string? CauseTitle,
    AutomationResult AutomationResult,
    SupportStatus SupportStatus,
    string? AssignedTo,
    int? Rating,
    string Summary,
    /// <summary>Quantos OUTROS chamados a mesma impressora da mesma máquina teve na janela de repetição.</summary>
    int RepeatCount,
    /// <summary>Para onde o atendimento foi, derivado só do resultado da automação.</summary>
    Destination Destination,
    /// <summary>Quantos passos e perguntas o atendimento teve e quanto durou.</summary>
    JourneySummary Journey);

public sealed record TicketPage(IReadOnlyList<TicketListItem> Items, int Total, int Page, int PageSize);

public sealed record SupportEventDto(DateTimeOffset AtUtc, string Technician, SupportEventKind Kind, string? Text);

/// <summary>O chamado aberto: a linha da lista, o relatório completo, o trabalho do suporte e o histórico da máquina.</summary>
public sealed record TicketDetail(
    TicketListItem Ticket,
    DiagnosticReport Report,
    IReadOnlyList<SupportEventDto> Events,
    IReadOnlyList<TicketListItem> History);

public sealed record Counters(
    int Total, int ResolvedAutomatically, int AwaitingSupport, int InProgress, int ClosedBySupport, int CancelledByUser);

/// <summary>Um dia do gráfico: quantos a automação resolveu sozinha e quantos foram para o suporte.</summary>
public sealed record DailyPoint(DateOnly Date, int ResolvedAutomatically, int Forwarded);

/// <summary>Os contadores do topo do painel. Real e demonstração sempre separados.</summary>
public sealed record TicketSummary(DateOnly From, DateOnly To, Counters Real, Counters Demo, IReadOnlyList<DailyPoint> Daily);

public sealed record ClientDto(string Code, string Name, bool Active);

/// <summary>Um modelo do catálogo de homologadas, como o painel mostra.</summary>
public sealed record CatalogModelDto(string Brand, string Model, PrinterCategory Category, bool OnlySantaCatarina, string? ApprovedVersion);

public sealed record AssignRequest(string? Technician);
public sealed record NoteRequest(string? Technician, string? Text);
public sealed record CloseRequest(string? Technician, string? Note);
public sealed record ReopenRequest(string? Technician);

public sealed record IngestResponse(int TicketNumber, bool Duplicate);

/// <summary>Como o servidor está rodando, para o painel avisar quando estiver exposto na rede.</summary>
public sealed record EnvironmentInfo(string Version, bool ListeningOnNetwork, bool InsecureHttpOnNetwork, int RepeatWindowDays);
