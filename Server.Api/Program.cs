using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Server.Api;
using AutomationPlatform.Server.Api.Catalog;
using AutomationPlatform.Server.Api.Data;
using AutomationPlatform.Server.Api.Ingestion;
using AutomationPlatform.Server.Api.Realtime;
using AutomationPlatform.Server.Api.Tickets;
using Microsoft.EntityFrameworkCore;

// O servidor do painel: recebe os relatórios das máquinas, guarda no SQLite e serve a API e o próprio painel.
// Aqui é a "composição": cada serviço é registrado no contêiner de injeção de dependência (o equivalente aos beans
// do Spring), e os controllers recebem o que precisam pelo construtor.
var builder = WebApplication.CreateBuilder(args);

var painelSection = builder.Configuration.GetSection("Painel");
var painel = painelSection.Get<PainelOptions>() ?? new PainelOptions();
builder.Services.Configure<PainelOptions>(painelSection);

// Por padrão, só esta máquina enxerga o servidor. Abrir para a rede é uma escolha explícita da configuração.
builder.WebHost.ConfigureKestrel(kestrel =>
{
    var https = builder.Environment.IsDevelopment();   // o certificado de desenvolvimento do .NET só existe aqui
    if (painel.ListenOnNetwork)
    {
        if (https) kestrel.ListenAnyIP(painel.HttpsPort, l => l.UseHttps());
        if (painel.AllowHttpOnNetwork) kestrel.ListenAnyIP(painel.HttpPort);
        else kestrel.ListenLocalhost(painel.HttpPort);
    }
    else
    {
        kestrel.ListenLocalhost(painel.HttpPort);
        if (https) kestrel.ListenLocalhost(painel.HttpsPort, l => l.UseHttps());
    }
});

var connection = builder.Configuration.GetConnectionString("Painel");
if (connection is null)
{
    var file = Path.Combine(builder.Environment.ContentRootPath, painel.DatabasePath);
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    connection = $"Data Source={file}";
}
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(connection));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => PrinterCatalog.Load(
    builder.Configuration["Painel:CatalogPath"] is { Length: > 0 } catalogPath ? catalogPath : PrinterCatalog.DefaultPath));
builder.Services.AddSingleton<IDriverPackageSource>(DriverCatalog.Default);
builder.Services.AddScoped<ReportIngestor>();
builder.Services.AddScoped<TicketQueries>();
builder.Services.AddSingleton<ITicketNotifier, SignalRTicketNotifier>();

// O mesmo JSON em todo lugar: enums como texto e acentos legíveis, como o ReportSerializer da automação.
builder.Services.AddControllers().AddJsonOptions(o => Json(o.JsonSerializerOptions));
builder.Services.ConfigureHttpJsonOptions(o => Json(o.SerializerOptions));
builder.Services.AddSignalR().AddJsonProtocol(o => Json(o.PayloadSerializerOptions));
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await ClientKeys.SyncAsync(db, app.Configuration.GetSection("Clients").Get<List<ClientOptions>>() ?? []);
    var reclassified = await CatalogClassifier.ReclassifyAllAsync(db, scope.ServiceProvider.GetRequiredService<PrinterCatalog>());
    if (reclassified > 0) app.Logger.LogInformation("Catálogo aplicado de novo: {Count} chamado(s) reclassificado(s).", reclassified);
}

if (painel is { ListenOnNetwork: true, AllowHttpOnNetwork: true })
    app.Logger.LogWarning("AVISO: o servidor aceita HTTP sem criptografia vindo da rede (modo de desenvolvimento). Use só numa rede de teste sua.");
if (painel.ListenOnNetwork)
    app.Logger.LogWarning("AVISO: o painel está aberto na rede e ainda não tem login.");

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapOpenApi();
app.MapControllers();
app.MapHub<TicketsHub>(TicketsHub.Path);
app.Map("/api/{**rest}", () => Results.NotFound());   // rota de API que não existe não cai no painel
app.MapFallbackToFile("index.html");                  // o painel (React) cuida das próprias rotas

app.Run();

static void Json(JsonSerializerOptions options)
{
    options.Converters.Add(new JsonStringEnumConverter());
    options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
    options.NumberHandling = JsonNumberHandling.Strict;   // número é número (o padrão web aceitaria "12" como texto)
}

/// <summary>Visível para os testes de integração (WebApplicationFactory).</summary>
public partial class Program;
