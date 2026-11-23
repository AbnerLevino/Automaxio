using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Data;
using AutomationPlatform.Server.Api.Ingestion;
using AutomationPlatform.Server.Api.Realtime;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutomationPlatform.Server.Tests;

/// <summary>Relógio que o teste avança na mão.</summary>
public sealed class ManualClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 11, 23, 15, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Anota os avisos de tempo real em vez de mandar pelo SignalR.</summary>
public sealed class RecordingNotifier : ITicketNotifier
{
    public List<string> Sent { get; } = [];
    public Task TicketCreatedAsync(int number, CancellationToken ct) { lock (Sent) Sent.Add($"criado:{number}"); return Task.CompletedTask; }
    public Task TicketUpdatedAsync(int number, CancellationToken ct) { lock (Sent) Sent.Add($"atualizado:{number}"); return Task.CompletedTask; }
}

/// <summary>
/// Sobe a API inteira em memória (sem rede), com um banco SQLite em memória que vive enquanto a fábrica existir
/// e passa pelas mesmas migrations do banco real. Cada teste cria a sua fábrica: bancos não se misturam.
/// </summary>
public sealed class PainelFactory : WebApplicationFactory<Program>
{
    public const string Client = "LOJA-01";
    public const string Key = "chave-loja-01";
    public const string OtherClient = "LOJA-02";
    public const string OtherKey = "chave-loja-02";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public ManualClock Clock { get; } = new();
    public RecordingNotifier Notifier { get; } = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public PainelFactory() => _connection.Open();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Clients:0:Code"] = Client, ["Clients:0:Name"] = "Loja Um", ["Clients:0:Key"] = Key,
            ["Clients:1:Code"] = OtherClient, ["Clients:1:Name"] = "Loja Dois", ["Clients:1:Key"] = OtherKey
        }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.RemoveAll<ITicketNotifier>();
            services.AddSingleton<ITicketNotifier>(Notifier);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }

    public HttpClient Machine(string key = Key)
    {
        var http = CreateClient();
        http.DefaultRequestHeaders.Add(ClientKeys.Header, key);
        return http;
    }

    /// <summary>Envia um relatório como a máquina do cliente faria (o mesmo JSON do ReportSerializer).</summary>
    public async Task<HttpResponseMessage> SendAsync(DiagnosticReport report, string key = Key)
    {
        using var http = Machine(key);
        var body = new StringContent(ReportSerializer.Serialize(report), System.Text.Encoding.UTF8, "application/json");
        return await http.PostAsync("/api/relatorios", body);
    }

    public async Task<int> SendOkAsync(DiagnosticReport report)
    {
        var response = await SendAsync(report);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<IngestBody>(Json))!.TicketNumber;
    }

    public sealed record IngestBody(int TicketNumber, bool Duplicate);

    public async Task<T> GetAsync<T>(string url)
    {
        using var http = CreateClient();
        var response = await http.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    public async Task<HttpResponseMessage> PostAsync(string url, object body)
    {
        using var http = CreateClient();
        return await http.PostAsJsonAsync(url, body, Json);
    }

    public T Db<T>(Func<AppDbContext, T> read)
    {
        using var scope = Services.CreateScope();
        return read(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
