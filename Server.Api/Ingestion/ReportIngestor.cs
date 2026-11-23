using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Catalog;
using AutomationPlatform.Server.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AutomationPlatform.Server.Api.Ingestion;

/// <summary>O que aconteceu com um relatório recebido.</summary>
public abstract record IngestResult
{
    public sealed record Created(int TicketNumber) : IngestResult;
    /// <summary>O mesmo atendimento já tinha chegado (reenvio da caixa de saída): nada foi duplicado.</summary>
    public sealed record Duplicate(int TicketNumber) : IngestResult;
    public sealed record Unauthorized : IngestResult;
    public sealed record Invalid(string Reason) : IngestResult;
}

/// <summary>
/// Recebe o relatório de uma máquina: valida, confere a chave do cliente, extrai as colunas e grava.
/// Receber duas vezes o mesmo <see cref="DiagnosticReport.ReportId"/> não cria um segundo chamado.
/// </summary>
public sealed class ReportIngestor(AppDbContext db, TimeProvider clock, PrinterCatalog catalog)
{
    /// <summary>Major da versão do relatório que este servidor entende ("1.x").</summary>
    public const string SupportedMajor = "1";

    public async Task<IngestResult> IngestAsync(DiagnosticReport report, string? installationKey, CancellationToken ct)
    {
        if (Validate(report) is { } problem) return new IngestResult.Invalid(problem);
        var origin = report.Origin!;
        var reportId = report.ReportId!.Value;

        // A chave precisa ser a do cliente que o relatório diz ser: uma máquina não envia em nome de outro cliente.
        var client = await db.Clients.AsNoTracking().FirstOrDefaultAsync(c => c.Code == origin.ClientCode.Trim(), ct);
        if (client is not { Active: true } || installationKey is null || !ClientKeys.Matches(installationKey, client.KeyHash))
            return new IngestResult.Unauthorized();

        if (await ExistingAsync(reportId, ct) is { } already) return new IngestResult.Duplicate(already);

        var facts = ReportFacts.From(report);
        var now = clock.GetUtcNow().UtcDateTime;
        var ticket = new Ticket
        {
            ReportId = reportId,
            ReceivedAtUtc = now,
            UpdatedAtUtc = now,
            StartedAtUtc = report.StartedAtUtc.UtcDateTime,
            CompletedAtUtc = report.CompletedAtUtc.UtcDateTime,
            ClientCode = client.Code,
            MachineName = origin.MachineName.Trim(),
            AppVersion = origin.AppVersion,
            IsDemo = origin.IsDemo,
            PrinterName = facts.PrinterName,
            DriverName = facts.DriverName,
            DriverVersion = facts.DriverVersion,
            DriverManufacturer = facts.DriverManufacturer,
            CauseCode = facts.CauseCode,
            CauseTitle = facts.CauseTitle,
            AutomationResult = facts.Result,
            SupportStatus = ReportFacts.InitialStatus(facts.Result),
            Rating = facts.Rating,
            Summary = facts.Summary,
            SchemaVersion = report.SchemaVersion,
            ReportJson = ReportSerializer.Serialize(report)
        };
        CatalogClassifier.Apply(ticket, catalog);
        db.Tickets.Add(ticket);

        try
        {
            await db.SaveChangesAsync(ct);
            return new IngestResult.Created(ticket.Id);
        }
        catch (DbUpdateException)
        {
            // Dois envios do mesmo atendimento ao mesmo tempo: o índice único segurou o segundo.
            db.ChangeTracker.Clear();
            if (await ExistingAsync(reportId, ct) is { } raced) return new IngestResult.Duplicate(raced);
            throw;
        }
    }

    private async Task<int?> ExistingAsync(Guid reportId, CancellationToken ct) =>
        await db.Tickets.Where(t => t.ReportId == reportId).Select(t => (int?)t.Id).FirstOrDefaultAsync(ct);

    private static string? Validate(DiagnosticReport report)
    {
        if (report.ReportId is not { } id || id == Guid.Empty) return "O relatório não tem reportId (versão 1.4 ou mais nova é necessária).";
        if (report.Origin is not { } origin || string.IsNullOrWhiteSpace(origin.ClientCode) || string.IsNullOrWhiteSpace(origin.MachineName))
            return "O relatório não diz de qual cliente e máquina veio (origin).";
        var major = report.SchemaVersion.Split('.')[0];
        if (major != SupportedMajor) return $"Versão de relatório não suportada: {report.SchemaVersion}.";
        if (origin.ClientCode.Length > 64 || origin.MachineName.Length > 256) return "Código do cliente ou nome da máquina longo demais.";
        return null;
    }
}
