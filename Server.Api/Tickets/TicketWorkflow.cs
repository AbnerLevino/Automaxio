using AutomationPlatform.Server.Api.Data;

namespace AutomationPlatform.Server.Api.Tickets;

/// <summary>
/// As transições permitidas de um chamado. Fica separado dos controllers para cada regra ter teste próprio:
/// <list type="bullet">
/// <item>assumir: só chamado aberto (aguardando ou já em atendimento, para passar a outro técnico);</item>
/// <item>anotar: em qualquer situação;</item>
/// <item>encerrar: só chamado aberto, e exige anotação (é ela que diz o que o técnico fez);</item>
/// <item>reabrir: só chamado fechado (por um técnico, pela automação ou cancelado), e volta para "Aguardando suporte".</item>
/// </list>
/// </summary>
public static class TicketWorkflow
{
    public const int MaxTechnicianLength = 80;
    public const int MaxTextLength = 2000;

    /// <summary>Null = permitido; senão, o motivo em português (vira um 409 ou 400 na API).</summary>
    public sealed record Outcome(bool Ok, string? Problem = null, bool IsConflict = false)
    {
        public static Outcome Done { get; } = new(true);
        public static Outcome Conflict(string problem) => new(false, problem, IsConflict: true);
        public static Outcome Invalid(string problem) => new(false, problem);
    }

    public static bool IsOpen(SupportStatus status) => status is SupportStatus.AwaitingSupport or SupportStatus.InProgress;

    public static Outcome Assign(Ticket ticket, string? technician, DateTime now)
    {
        if (Clean(technician, MaxTechnicianLength) is not { } who) return Outcome.Invalid("Informe o nome do técnico.");
        if (!IsOpen(ticket.SupportStatus)) return Outcome.Conflict("O chamado está fechado. Reabra antes de assumir.");
        if (ticket.SupportStatus == SupportStatus.InProgress && ticket.AssignedTo == who)
            return Outcome.Conflict("Você já está com este chamado.");

        ticket.SupportStatus = SupportStatus.InProgress;
        ticket.AssignedTo = who;
        Record(ticket, who, SupportEventKind.Assigned, null, now);
        return Outcome.Done;
    }

    public static Outcome AddNote(Ticket ticket, string? technician, string? text, DateTime now)
    {
        if (Clean(technician, MaxTechnicianLength) is not { } who) return Outcome.Invalid("Informe o nome do técnico.");
        if (Clean(text, MaxTextLength) is not { } note) return Outcome.Invalid($"Escreva a anotação (até {MaxTextLength} letras).");

        Record(ticket, who, SupportEventKind.Note, note, now);
        return Outcome.Done;
    }

    public static Outcome Close(Ticket ticket, string? technician, string? note, DateTime now)
    {
        if (Clean(technician, MaxTechnicianLength) is not { } who) return Outcome.Invalid("Informe o nome do técnico.");
        if (Clean(note, MaxTextLength) is not { } text) return Outcome.Invalid("Para encerrar, escreva o que foi feito.");
        if (!IsOpen(ticket.SupportStatus)) return Outcome.Conflict("O chamado já está fechado.");

        ticket.SupportStatus = SupportStatus.ClosedBySupport;
        ticket.AssignedTo ??= who;
        Record(ticket, who, SupportEventKind.Closed, text, now);
        return Outcome.Done;
    }

    public static Outcome Reopen(Ticket ticket, string? technician, DateTime now)
    {
        if (Clean(technician, MaxTechnicianLength) is not { } who) return Outcome.Invalid("Informe o nome do técnico.");
        if (IsOpen(ticket.SupportStatus)) return Outcome.Conflict("O chamado já está aberto.");

        ticket.SupportStatus = SupportStatus.AwaitingSupport;
        ticket.AssignedTo = null;
        Record(ticket, who, SupportEventKind.Reopened, null, now);
        return Outcome.Done;
    }

    private static void Record(Ticket ticket, string who, SupportEventKind kind, string? text, DateTime now)
    {
        ticket.Events.Add(new SupportEvent { AtUtc = now, Technician = who, Kind = kind, Text = text });
        ticket.UpdatedAtUtc = now;
    }

    private static string? Clean(string? value, int max)
    {
        var text = value?.Trim();
        return string.IsNullOrEmpty(text) || text.Length > max ? null : text;
    }
}
