using AutomationPlatform.Server.Api.Data;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Tests;

/// <summary>As regras de transição sem API nem banco: cada situação contra cada ação.</summary>
public class TicketWorkflowTests
{
    private static readonly DateTime Now = new(2026, 11, 23, 12, 0, 0, DateTimeKind.Utc);

    private static Ticket In(SupportStatus status, string? assigned = null) => new()
    {
        ClientCode = "C", MachineName = "M", Summary = "s", SchemaVersion = "1.4", ReportJson = "{}",
        SupportStatus = status, AssignedTo = assigned
    };

    [Theory]
    [InlineData(SupportStatus.AwaitingSupport, true)]
    [InlineData(SupportStatus.InProgress, true)]
    [InlineData(SupportStatus.ClosedBySupport, false)]
    [InlineData(SupportStatus.ClosedAutomatically, false)]
    [InlineData(SupportStatus.CancelledByUser, false)]
    public void So_chamado_aberto_pode_ser_assumido_e_encerrado(SupportStatus status, bool allowed)
    {
        Assert.Equal(allowed, TicketWorkflow.Assign(In(status, "Outro"), "Abner", Now).Ok);
        Assert.Equal(allowed, TicketWorkflow.Close(In(status), "Abner", "feito", Now).Ok);
        Assert.Equal(!allowed, TicketWorkflow.Reopen(In(status), "Abner", Now).Ok);
    }

    [Fact]
    public void Anotar_vale_em_qualquer_situacao_mas_exige_texto()
    {
        foreach (var status in Enum.GetValues<SupportStatus>())
            Assert.True(TicketWorkflow.AddNote(In(status), "Abner", "olhei", Now).Ok);

        Assert.False(TicketWorkflow.AddNote(In(SupportStatus.InProgress), "Abner", " ", Now).Ok);
        Assert.False(TicketWorkflow.AddNote(In(SupportStatus.InProgress), "Abner", new string('a', TicketWorkflow.MaxTextLength + 1), Now).Ok);
    }

    [Fact]
    public void Encerrar_sem_ter_assumido_registra_quem_encerrou_como_responsavel()
    {
        var ticket = In(SupportStatus.AwaitingSupport);

        TicketWorkflow.Close(ticket, "  Abner  ", "feito", Now);

        Assert.Equal("Abner", ticket.AssignedTo);
        Assert.Equal(Now, ticket.UpdatedAtUtc);
        Assert.Equal(SupportEventKind.Closed, Assert.Single(ticket.Events).Kind);
    }

    [Fact]
    public void Recusa_nao_altera_nada()
    {
        var ticket = In(SupportStatus.ClosedBySupport, "Abner");

        var outcome = TicketWorkflow.Assign(ticket, "Ana", Now);

        Assert.True(outcome.IsConflict);
        Assert.Equal(SupportStatus.ClosedBySupport, ticket.SupportStatus);
        Assert.Equal("Abner", ticket.AssignedTo);
        Assert.Empty(ticket.Events);
    }
}
