using System.Net;
using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Data;
using AutomationPlatform.Server.Api.Ingestion;
using AutomationPlatform.Server.Api.Tickets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutomationPlatform.Server.Tests;

public class IngestionTests
{
    [Fact]
    public async Task Relatorio_valido_vira_chamado_com_as_colunas_extraidas_e_o_relatorio_inteiro_guardado()
    {
        using var painel = new PainelFactory();
        var report = Reports.Make(rating: 2);

        var response = await painel.SendAsync(report);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/chamados/1", response.Headers.Location!.AbsolutePath);
        var detail = await painel.GetAsync<TicketDetail>("/api/chamados/1");
        Assert.Equal(1, detail.Ticket.Number);
        Assert.Equal("Loja Um", detail.Ticket.ClientName);
        Assert.Equal("CAIXA-01", detail.Ticket.MachineName);
        Assert.Equal("Elgin I9", detail.Ticket.PrinterName);
        Assert.Equal("printer.paused", detail.Ticket.CauseCode);
        Assert.Equal("Impressora pausada", detail.Ticket.CauseTitle);
        Assert.Equal(AutomationResult.NotResolved, detail.Ticket.AutomationResult);
        Assert.Equal(SupportStatus.AwaitingSupport, detail.Ticket.SupportStatus);
        Assert.Equal(2, detail.Ticket.Rating);
        Assert.Equal(report.ReportId, detail.Report.ReportId);
        Assert.Equal(report.Timeline.Count, detail.Report.Timeline.Count);
        Assert.Equal(["criado:1"], painel.Notifier.Sent);
    }

    [Fact]
    public async Task Reenviar_o_mesmo_atendimento_nao_cria_outro_chamado()
    {
        using var painel = new PainelFactory();
        var report = Reports.Make();

        var first = await painel.SendAsync(report);
        var again = await painel.SendAsync(report);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("\"duplicate\":true", await again.Content.ReadAsStringAsync());
        Assert.Equal(1, painel.Db(db => db.Tickets.Count()));
        Assert.Single(painel.Notifier.Sent);
    }

    [Theory]
    [InlineData("chave-errada")]
    [InlineData(PainelFactory.OtherKey)]   // chave verdadeira, mas de OUTRO cliente
    [InlineData("")]
    public async Task Chave_que_nao_e_do_cliente_do_relatorio_e_recusada(string key)
    {
        using var painel = new PainelFactory();

        var response = await painel.SendAsync(Reports.Make(), key);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, painel.Db(db => db.Tickets.Count()));
    }

    [Fact]
    public async Task Sem_cabecalho_de_chave_e_recusado()
    {
        using var painel = new PainelFactory();
        using var http = painel.CreateClient();

        var response = await http.PostAsync("/api/relatorios",
            new StringContent(ReportSerializer.Serialize(Reports.Make()), System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Cliente_desconhecido_e_recusado()
    {
        using var painel = new PainelFactory();

        var response = await painel.SendAsync(Reports.Make(client: "NINGUEM"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    public static TheoryData<string, DiagnosticReport> Invalid => new()
    {
        { "sem reportId", Reports.Make() with { ReportId = null } },
        { "sem origem", Reports.Make() with { Origin = null } },
        { "sem máquina", Reports.Make() with { Origin = new ReportOrigin(PainelFactory.Client, " ", "1", false) } },
        { "versão 2", Reports.Make() with { SchemaVersion = "2.0" } }
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task Relatorio_incompleto_ou_de_versao_desconhecida_e_recusado_com_o_motivo(string _, DiagnosticReport report)
    {
        using var painel = new PainelFactory();

        var response = await painel.SendAsync(report);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, painel.Db(db => db.Tickets.Count()));
    }

    [Fact]
    public async Task Relatorio_maior_que_o_limite_e_recusado()
    {
        using var painel = new PainelFactory();
        var huge = Reports.Make() with { Summary = new string('x', ReportsControllerLimit + 10) };

        var response = await painel.SendAsync(huge);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    private const int ReportsControllerLimit = Api.Controllers.ReportsController.MaxReportBytes;

    [Fact]
    public async Task Cliente_que_sai_da_configuracao_fica_inativo_e_nao_envia_mais_mas_continua_existindo()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make());

        using (var scope = painel.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await ClientKeys.SyncAsync(db, [new ClientOptions { Code = PainelFactory.OtherClient, Name = "Loja Dois", Key = PainelFactory.OtherKey }]);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await painel.SendAsync(Reports.Make())).StatusCode);
        var client = painel.Db(db => db.Clients.AsNoTracking().Single(c => c.Code == PainelFactory.Client));
        Assert.False(client.Active);
        Assert.Equal(1, painel.Db(db => db.Tickets.Count()));
    }

    [Fact]
    public void Chave_e_guardada_como_hash_e_conferida_sem_vazar_tempo()
    {
        var hash = ClientKeys.Hash("segredo");

        Assert.DoesNotContain("segredo", hash);
        Assert.True(ClientKeys.Matches("segredo", hash));
        Assert.False(ClientKeys.Matches("Segredo", hash));
    }
}
