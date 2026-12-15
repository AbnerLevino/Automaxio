using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Analysis;
using AutomationPlatform.Server.Api.Catalog;
using AutomationPlatform.Server.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutomationPlatform.Server.Api.Tickets;

/// <summary>
/// Os filtros da lista. Datas são dias do calendário local (o que o técnico vê), de e até inclusivos, e contam pela
/// data do atendimento na máquina (<c>StartedAtUtc</c>), não pela chegada ao painel: um relatório que ficou dias na
/// caixa de saída aparece no dia em que o problema aconteceu.
/// </summary>
public sealed record TicketFilter(
    SupportStatus? Status = null,
    AutomationResult? Result = null,
    string? Client = null,
    PrinterCategory? Category = null,
    DateOnly? From = null,
    DateOnly? To = null,
    bool? Demo = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 25,
    Destination? Destination = null,
    string? Cause = null,
    /// <summary>A chave do passo ou da pergunta onde o atendimento parou (cancelado ou abandonado).</summary>
    string? StoppedAt = null,
    /// <summary>A chave de uma pergunta que o usuário respondeu e, junto, a resposta (opcional).</summary>
    string? Question = null,
    string? Answer = null);

/// <summary>As leituras do painel: lista, chamado, resumo. Só lê; quem altera é o <see cref="TicketWorkflow"/>.</summary>
public sealed class TicketQueries(AppDbContext db, IOptions<PainelOptions> options, TimeProvider clock)
{
    public const int MaxPageSize = 100;
    private TimeSpan RepeatWindow => TimeSpan.FromDays(options.Value.RepeatWindowDays);

    public async Task<TicketPage> ListAsync(TicketFilter filter, CancellationToken ct)
    {
        var page = Math.Max(1, filter.Page);
        var size = Math.Clamp(filter.PageSize, 1, MaxPageSize);

        var query = db.Tickets.AsNoTracking().AsQueryable();
        if (filter.Status is { } status) query = query.Where(t => t.SupportStatus == status);
        if (filter.Result is { } result) query = query.Where(t => t.AutomationResult == result);
        if (!string.IsNullOrWhiteSpace(filter.Client)) query = query.Where(t => t.ClientCode == filter.Client.Trim());
        if (filter.Category is { } category) query = query.Where(t => t.PrinterCategory == category);
        if (filter.Destination is { } destination)
        {
            var results = Destinations.Results(destination);
            query = query.Where(t => results.Contains(t.AutomationResult));
        }
        if (!string.IsNullOrWhiteSpace(filter.Cause)) query = query.Where(t => t.CauseCode == filter.Cause);
        query = InPeriod(query, filter.From, filter.To, filter.Demo);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = $"%{filter.Search.Trim()}%";
            var number = int.TryParse(filter.Search.Trim().TrimStart('#'), out var n) ? n : -1;
            query = query.Where(t => t.Id == number
                || EF.Functions.Like(t.MachineName, term) || EF.Functions.Like(t.PrinterName!, term)
                || EF.Functions.Like(t.ClientCode, term) || EF.Functions.Like(t.CauseTitle!, term)
                || EF.Functions.Like(t.PrinterModel!, term) || EF.Functions.Like(t.DriverName!, term));
        }

        // A ordem continua pela chegada: o que acabou de entrar fica no topo, mesmo que o atendimento seja antigo.
        var ordered = query.OrderByDescending(t => t.ReceivedAtUtc).ThenByDescending(t => t.Id);

        // "Parou em" e "respondeu" moram dentro da linha do tempo, não em colunas: o banco filtra o resto e o resto se confere
        // aqui, no relatório de cada um (a mesma abordagem da análise, que lê os relatórios guardados).
        if (filter.StoppedAt is not null || filter.Question is not null)
        {
            var matching = (await ordered.ToListAsync(ct)).Where(t => InsideJourney(t, filter)).ToList();
            var slice = matching.Skip((page - 1) * size).Take(size).ToList();
            return new TicketPage(await ToItemsAsync(slice, ct), matching.Count, page, size);
        }

        var total = await query.CountAsync(ct);
        var tickets = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(ct);

        return new TicketPage(await ToItemsAsync(tickets, ct), total, page, size);
    }

    private static bool InsideJourney(Ticket ticket, TicketFilter filter)
    {
        var report = ReportSerializer.Deserialize(ticket.ReportJson);
        if (filter.StoppedAt is not null
            && JourneyAnalyzer.StoppedAt(new JourneyInput(ticket.Id, ticket.AutomationResult, report))?.Key != filter.StoppedAt)
            return false;
        return filter.Question is null || JourneyAnalyzer.AnswersOf(report).Any(a =>
            a.QuestionKey == filter.Question && (filter.Answer is null || a.Answer == filter.Answer));
    }

    /// <summary>
    /// Os atendimentos do período, prontos para a análise: o relatório já lido e os fatos que o chamado guarda em colunas.
    /// Sem datas, todos. As datas são dias do calendário local, como no resto do painel.
    /// </summary>
    public async Task<IReadOnlyList<JourneyInput>> InputsAsync(DateOnly? from, DateOnly? to, bool? demo, CancellationToken ct)
    {
        var rows = await InPeriod(db.Tickets.AsNoTracking(), from, to, demo).OrderBy(t => t.StartedAtUtc).ThenBy(t => t.Id).ToListAsync(ct);
        var items = await ToItemsAsync(rows, ct);
        return rows.Zip(items, (t, item) => new JourneyInput(
            t.Id, t.AutomationResult, ReportSerializer.Deserialize(t.ReportJson),
            new AttendanceFacts(item.CauseCode, item.CauseTitle, item.PrinterCategory, item.PrinterBrand, item.PrinterModel,
                item.DriverStatus, item.RepeatCount))).ToList();
    }

    private static IQueryable<Ticket> InPeriod(IQueryable<Ticket> query, DateOnly? from, DateOnly? to, bool? demo)
    {
        if (demo is { } isDemo) query = query.Where(t => t.IsDemo == isDemo);
        if (from is { } first) { var start = LocalDayStartUtc(first); query = query.Where(t => t.StartedAtUtc >= start); }
        if (to is { } last) { var end = LocalDayStartUtc(last.AddDays(1)); query = query.Where(t => t.StartedAtUtc < end); }
        return query;
    }

    public async Task<TicketDetail?> GetAsync(int number, CancellationToken ct)
    {
        var ticket = await db.Tickets.AsNoTracking().Include(t => t.Events).FirstOrDefaultAsync(t => t.Id == number, ct);
        if (ticket is null) return null;

        // Histórico: os outros chamados da mesma máquina (a mesma impressora aparece primeiro no painel).
        var history = await db.Tickets.AsNoTracking()
            .Where(t => t.ClientCode == ticket.ClientCode && t.MachineName == ticket.MachineName && t.Id != ticket.Id)
            .OrderByDescending(t => t.ReceivedAtUtc).Take(20).ToListAsync(ct);

        var items = await ToItemsAsync([ticket, .. history], ct);
        var events = ticket.Events.OrderBy(e => e.AtUtc).ThenBy(e => e.Id)
            .Select(e => new SupportEventDto(Utc(e.AtUtc), e.Technician, e.Kind, e.Text)).ToList();
        return new TicketDetail(items[0], ReportSerializer.Deserialize(ticket.ReportJson), events, items.Skip(1).ToList());
    }

    /// <summary>Contadores e gráfico por dia, contados pela data do atendimento (como o filtro da lista).</summary>
    public async Task<TicketSummary> SummaryAsync(DateOnly? from, DateOnly? to, bool? demo, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.Local).DateTime);
        var last = to ?? today;
        var first = from ?? last.AddDays(-13);
        if (first > last) (first, last) = (last, first);

        var start = LocalDayStartUtc(first);
        var end = LocalDayStartUtc(last.AddDays(1));
        var rows = await db.Tickets.AsNoTracking()
            .Where(t => t.StartedAtUtc >= start && t.StartedAtUtc < end)
            .Select(t => new { t.StartedAtUtc, t.IsDemo, t.AutomationResult, t.SupportStatus })
            .ToListAsync(ct);

        Counters Count(bool isDemo)
        {
            var set = rows.Where(r => r.IsDemo == isDemo).ToList();
            return new Counters(
                set.Count,
                set.Count(r => r.AutomationResult == AutomationResult.Resolved),
                set.Count(r => r.SupportStatus == SupportStatus.AwaitingSupport),
                set.Count(r => r.SupportStatus == SupportStatus.InProgress),
                set.Count(r => r.SupportStatus == SupportStatus.ClosedBySupport),
                set.Count(r => r.SupportStatus == SupportStatus.CancelledByUser));
        }

        var chart = rows.Where(r => demo is null || r.IsDemo == demo).ToList();
        var daily = new List<DailyPoint>();
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            var ofDay = chart.Where(r => LocalDay(r.StartedAtUtc) == day).ToList();
            daily.Add(new DailyPoint(day,
                ofDay.Count(r => r.AutomationResult == AutomationResult.Resolved),
                ofDay.Count(r => Forwarded(r.AutomationResult))));
        }

        return new TicketSummary(first, last, Count(isDemo: false), Count(isDemo: true), daily);
    }

    public async Task<IReadOnlyList<ClientDto>> ClientsAsync(CancellationToken ct) =>
        await db.Clients.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new ClientDto(c.Code, c.Name, c.Active)).ToListAsync(ct);

    /// <summary>Foi para a fila do suporte: tudo que não foi resolvido nem cancelado pelo usuário.</summary>
    public static bool Forwarded(AutomationResult result) =>
        result is AutomationResult.NotResolved or AutomationResult.Inconclusive or AutomationResult.Abandoned or AutomationResult.Failed;

    /// <summary>Monta as linhas, com o nome do cliente e quantos chamados anteriores a mesma impressora teve na janela.</summary>
    private async Task<List<TicketListItem>> ToItemsAsync(IReadOnlyList<Ticket> tickets, CancellationToken ct)
    {
        if (tickets.Count == 0) return [];

        var names = await db.Clients.AsNoTracking().ToDictionaryAsync(c => c.Code, c => c.Name, ct);
        var earliest = tickets.Min(t => t.ReceivedAtUtc) - RepeatWindow;
        var machines = tickets.Select(t => t.MachineName).Distinct().ToList();
        var neighbours = await db.Tickets.AsNoTracking()
            .Where(t => t.ReceivedAtUtc >= earliest && t.PrinterName != null && machines.Contains(t.MachineName))
            .Select(t => new { t.Id, t.ClientCode, t.MachineName, t.PrinterName, t.ReceivedAtUtc })
            .ToListAsync(ct);

        return tickets.Select(t =>
        {
            var repeats = t.PrinterName is null ? 0 : neighbours.Count(o =>
                o.Id != t.Id && o.ClientCode == t.ClientCode && o.MachineName == t.MachineName
                && string.Equals(o.PrinterName, t.PrinterName, StringComparison.OrdinalIgnoreCase)
                && o.ReceivedAtUtc <= t.ReceivedAtUtc && o.ReceivedAtUtc > t.ReceivedAtUtc - RepeatWindow);

            return new TicketListItem(
                t.Id, Utc(t.ReceivedAtUtc), Utc(t.StartedAtUtc), t.ClientCode, names.GetValueOrDefault(t.ClientCode, t.ClientCode),
                t.MachineName, t.IsDemo, t.PrinterName,
                t.PrinterBrand, t.PrinterModel, t.PrinterCategory, t.OnlySantaCatarina,
                t.DriverName, t.DriverVersion, t.DriverManufacturer, t.ApprovedDriverVersion, t.DriverStatus,
                t.CauseCode, t.CauseTitle, t.AutomationResult, t.SupportStatus,
                t.AssignedTo, t.Rating, t.Summary, repeats,
                Destinations.Of(t.AutomationResult), JourneyAnalyzer.Summarize(ReportSerializer.Deserialize(t.ReportJson)));
        }).ToList();
    }

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static DateTime LocalDayStartUtc(DateOnly day) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), TimeZoneInfo.Local);

    private static DateOnly LocalDay(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.Local));
}
