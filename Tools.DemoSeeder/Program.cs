using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Engine;
using AutomationPlatform.Platform.Windows;
using AutomationPlatform.Tools.DemoSeeder;

// Enche o painel com atendimentos de DEMONSTRAÇÃO (isDemo = true), espalhados nos últimos dias.
// Cada atendimento é o fluxo guiado de verdade rodando sobre os dados falsos do DemoPrintingProvider, com as respostas
// do usuário programadas por perfil. Nada lê nem altera o Windows desta máquina.
//
//   dotnet run --project Tools.DemoSeeder -- [--servidor http://localhost:5180] [--dias 14] [--semente 7] [--simular]
//
// A mesma semente gera os mesmos atendimentos (os mesmos ReportId): rodar de novo não duplica nada no painel.

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

var server = new Uri(Option("--servidor") ?? "http://localhost:5180", UriKind.Absolute);
var days = int.Parse(Option("--dias") ?? "14");
var seed = int.Parse(Option("--semente") ?? "7");
var dryRun = args.Contains("--simular");

// Clientes de demonstração do appsettings.Development.json (chaves públicas, só de desenvolvimento).
(string Code, string Key, string[] Machines)[] clients =
[
    ("MERCADO-BOM", "dev-chave-mercado-bom", ["CAIXA-01", "CAIXA-02", "CAIXA-03", "ESCRITORIO"]),
    ("FARMACIA-SUL", "dev-chave-farmacia-sul", ["BALCAO-01", "BALCAO-02", "GERENCIA"]),
    ("LOJA-CENTRO", "dev-chave-loja-centro", ["PDV-01", "PDV-02", "ESTOQUE"])
];
string[] technicians = ["Abner", "Carla", "Diego"];
string[] closingNotes =
[
    "Acessei a máquina remotamente e reinstalei o driver. Cliente confirmou a impressão.",
    "Orientei por telefone; era o cabo USB solto atrás do caixa.",
    "Troquei a porta da fila para a correta. Testado com o cliente.",
    "Visita técnica: impressora com defeito no sensor de papel, enviada para conserto."
];

var random = new Random(seed);
var http = new HttpClient { BaseAddress = server, Timeout = TimeSpan.FromSeconds(15) };
var today = DateOnly.FromDateTime(DateTime.Now);
var counts = new Dictionary<string, int>();
int sent = 0, duplicates = 0, failures = 0;

Console.WriteLine(dryRun
    ? $"Simulando {days} dias de atendimentos de demonstração (nada será enviado)."
    : $"Enviando {days} dias de atendimentos de demonstração para {server}");

for (var back = days - 1; back >= 0; back--)
{
    var day = today.AddDays(-back);
    var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
    var howMany = weekend ? random.Next(0, 2) : random.Next(2, 6);

    // Horários do dia em ordem, entre 8h e 18h (hora local); hoje, só até agora.
    var times = Enumerable.Range(0, howMany)
        .Select(_ => day.ToDateTime(new TimeOnly(8, 0)).AddMinutes(random.Next(0, 10 * 60)))
        .Where(t => t <= DateTime.Now).Order().ToList();

    foreach (var localTime in times)
    {
        var client = clients[random.Next(clients.Length)];
        var machine = client.Machines[random.Next(client.Machines.Length)];
        var profile = DemoProfiles.Pick(random);
        var reportId = NextGuid(random);
        var clockSeed = random.Next();
        var supportRoll = random.NextDouble();
        var technician = technicians[random.Next(technicians.Length)];
        var note = closingNotes[random.Next(closingNotes.Length)];

        var started = new DateTimeOffset(localTime, TimeZoneInfo.Local.GetUtcOffset(localTime)).ToUniversalTime();
        var report = await RunAsync(profile, new SteppingClock(started, clockSeed)) with
        {
            ReportId = reportId,
            Origin = new ReportOrigin(client.Code, machine, "1.0.0-demo", IsDemo: true)
        };

        var result = report.Closing?.Result.ToString() ?? report.ExecutionStatus.ToString();
        counts[result] = counts.GetValueOrDefault(result) + 1;
        Console.Write($"{localTime:dd/MM HH:mm}  {client.Code,-12} {machine,-10} {profile.Name,-20} -> {result,-13}");

        if (dryRun) { Console.WriteLine(); continue; }

        var (number, duplicate, error) = await SendAsync(report, client.Key);
        if (error is not null) { failures++; Console.WriteLine($" ERRO: {error}"); continue; }
        if (duplicate) { duplicates++; Console.WriteLine($" #{number} (já estava no painel)"); continue; }
        sent++;
        Console.Write($" #{number}");

        // Parte do que foi para o suporte já foi pega por um técnico (e parte, encerrada). Só nos dias anteriores a hoje.
        if (Forwarded(report) && back > 0 && supportRoll < 0.6)
        {
            await PostAsync($"api/chamados/{number}/assumir", new { technician });
            if (supportRoll < 0.4)
            {
                await PostAsync($"api/chamados/{number}/encerrar", new { technician, note });
                Console.Write($"  encerrado por {technician}");
            }
            else Console.Write($"  com {technician}");
        }
        Console.WriteLine();
    }
}

Console.WriteLine();
Console.WriteLine("Resultados: " + string.Join(", ", counts.OrderByDescending(c => c.Value).Select(c => $"{c.Key} {c.Value}")));
if (!dryRun) Console.WriteLine($"Enviados: {sent}. Já estavam no painel: {duplicates}. Falhas: {failures}.");
return failures == 0 ? 0 : 1;

// ---------- funções ----------

string? Option(string name)
{
    var at = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
    return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
}

// Um atendimento inteiro: o mesmo fluxo e as mesmas peças que a janela usa no modo demonstração ("--demo <cenario>").
static async Task<DiagnosticReport> RunAsync(DemoProfile profile, SteppingClock clock)
{
    var parts = PrintingComposition.CreateDemoGuidedParts(profile.Scenario)
        ?? throw new InvalidOperationException($"Cenário de demonstração desconhecido: '{profile.Scenario}'.");
    var user = new ScriptedUser(profile);
    var flow = new GuidedNotPrintingFlow(parts.Scenario, new ActionCatalog(parts.Actions),
        new RemediationPipeline(new InMemoryAuditLog(), clock), user, clock);

    using var cancel = new CancellationTokenSource();
    var running = flow.RunAsync(new Silent(), cancel.Token);
    if (await Task.WhenAny(running, user.Stalled) == running)
        return WithFeedback(await running, profile, clock);

    // Abandono: ninguém respondeu. A janela espera 15 minutos, para o fluxo e manda o que aconteceu até ali.
    clock.Advance(TimeSpan.FromMinutes(15));
    var abandoned = flow.AbandonedReport("O atendimento ficou 15 minutos sem resposta e foi encerrado. Nada mais foi alterado.");
    await cancel.CancelAsync();
    try { await running; } catch (OperationCanceledException) { /* o fluxo só estava esperando a resposta */ }
    return abandoned;
}

// A avaliação, como a janela faz: só quando o atendimento terminou e não foi cancelado, e só se o perfil avaliou.
static DiagnosticReport WithFeedback(DiagnosticReport report, DemoProfile profile, TimeProvider clock)
{
    var worthRating = report.ExecutionStatus == ExecutionStatus.Completed && report.Closing is { Result: not FlowResult.Cancelled };
    var feedback = ServiceFeedback.Create(profile.Rating, profile.Comment);
    if (!worthRating || feedback.IsEmpty) return report;

    var parts = new List<string>();
    if (feedback.Rating is { } rating) parts.Add($"Nota {rating} de 5");
    if (feedback.Comment is { } comment) parts.Add($"\"{comment}\"");
    return report with
    {
        Feedback = feedback,
        Timeline = [.. report.Timeline, new TimelineEntry(clock.GetUtcNow(), TimelineKind.Feedback,
            "Avaliação do usuário: " + string.Join(", ", parts),
            feedback.Rating is { } r ? new Dictionary<string, string> { ["rating"] = r.ToString() } : null)]
    };
}

static bool Forwarded(DiagnosticReport report) =>
    report.ExecutionStatus != ExecutionStatus.Completed
    || report.Closing?.Result is FlowResult.NotResolved or FlowResult.Inconclusive or FlowResult.Abandoned;

static Guid NextGuid(Random random)
{
    var bytes = new byte[16];
    random.NextBytes(bytes);
    return new Guid(bytes);
}

async Task<(int Number, bool Duplicate, string? Error)> SendAsync(DiagnosticReport report, string key)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, "api/relatorios")
    {
        Content = new StringContent(ReportSerializer.Serialize(report), Encoding.UTF8, "application/json")
    };
    request.Headers.Add("X-Installation-Key", key);
    try
    {
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            return (0, false, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (body.RootElement.GetProperty("ticketNumber").GetInt32(), body.RootElement.GetProperty("duplicate").GetBoolean(), null);
    }
    catch (HttpRequestException ex)
    {
        return (0, false, $"não consegui falar com {server} ({ex.Message}). O servidor está rodando?");
    }
}

async Task PostAsync(string url, object body)
{
    using var response = await http.PostAsJsonAsync(url, body);
    if (!response.IsSuccessStatusCode)
        Console.Write($"  [{url}: {(int)response.StatusCode}]");
}

/// <summary>Ninguém olha a tela: os eventos do fluxo vão para a linha do tempo do relatório e param aí.</summary>
internal sealed class Silent : IProgress<GuidedEvent>
{
    public void Report(GuidedEvent value) { }
}
