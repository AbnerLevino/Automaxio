using System.Net;
using System.Net.Http.Json;
using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Tests;

public class TicketsApiTests
{
    // ---------- lista ----------

    [Fact]
    public async Task Lista_vem_do_mais_novo_para_o_mais_antigo_e_filtra_por_situacao()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, machine: "PDV-1"));
        painel.Clock.Now += TimeSpan.FromMinutes(5);
        await painel.SendOkAsync(Reports.Make(FlowResult.NotResolved, machine: "PDV-2"));

        var all = await painel.GetAsync<TicketPage>("/api/chamados");
        var waiting = await painel.GetAsync<TicketPage>("/api/chamados?situacao=AwaitingSupport");

        Assert.Equal(["PDV-2", "PDV-1"], all.Items.Select(i => i.MachineName));
        Assert.Equal(2, all.Total);
        Assert.Equal("PDV-2", Assert.Single(waiting.Items).MachineName);
    }

    [Fact]
    public async Task Filtra_por_demonstracao_cliente_e_resultado()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, demo: true));
        await painel.SendOkAsync(Reports.Make(FlowResult.Abandoned));

        Assert.Single((await painel.GetAsync<TicketPage>("/api/chamados?demo=true")).Items);
        Assert.Single((await painel.GetAsync<TicketPage>("/api/chamados?resultado=Abandoned")).Items);
        Assert.Equal(2, (await painel.GetAsync<TicketPage>($"/api/chamados?cliente={PainelFactory.Client}")).Total);
        Assert.Empty((await painel.GetAsync<TicketPage>($"/api/chamados?cliente={PainelFactory.OtherClient}")).Items);
    }

    [Fact]
    public async Task Busca_por_maquina_impressora_ou_numero_do_chamado()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-07", printer: "Zebra ZD220"));
        await painel.SendOkAsync(Reports.Make(machine: "ESTOQUE", printer: "Bematech MP-4200 TH"));

        Assert.Equal("CAIXA-07", Assert.Single((await painel.GetAsync<TicketPage>("/api/chamados?busca=caixa")).Items).MachineName);
        Assert.Equal("ESTOQUE", Assert.Single((await painel.GetAsync<TicketPage>("/api/chamados?busca=4200")).Items).MachineName);
        Assert.Equal(2, Assert.Single((await painel.GetAsync<TicketPage>("/api/chamados?busca=%232")).Items).Number);
    }

    [Fact]
    public async Task Paginacao_respeita_o_tamanho_e_o_limite_maximo()
    {
        using var painel = new PainelFactory();
        for (var i = 0; i < 5; i++) await painel.SendOkAsync(Reports.Make(machine: $"PDV-{i}"));

        var second = await painel.GetAsync<TicketPage>("/api/chamados?pagina=2&tamanho=2");
        var capped = await painel.GetAsync<TicketPage>("/api/chamados?tamanho=5000");

        Assert.Equal(2, second.Items.Count);
        Assert.Equal(5, second.Total);
        Assert.Equal(TicketQueries.MaxPageSize, capped.PageSize);
    }

    [Fact]
    public async Task Chamado_repetido_conta_os_anteriores_da_mesma_impressora_na_janela_de_30_dias()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-01", printer: "Elgin I9"));
        painel.Clock.Now += TimeSpan.FromDays(2);
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-01", printer: "Elgin I9"));
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-01", printer: "Outra"));       // outra impressora
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-09", printer: "Elgin I9"));    // outra máquina
        painel.Clock.Now += TimeSpan.FromDays(1);
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-01", printer: "Elgin I9"));
        painel.Clock.Now += TimeSpan.FromDays(40);
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-01", printer: "Elgin I9"));    // fora da janela

        var items = (await painel.GetAsync<TicketPage>("/api/chamados")).Items.ToDictionary(i => i.Number, i => i.RepeatCount);

        Assert.Equal(0, items[1]);
        Assert.Equal(1, items[2]);
        Assert.Equal(0, items[3]);
        Assert.Equal(0, items[4]);
        Assert.Equal(2, items[5]);
        Assert.Equal(0, items[6]);
    }

    [Fact]
    public async Task Reincidencia_nao_diferencia_maiusculas_no_nome_da_impressora()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-01", printer: "Elgin I9"));
        painel.Clock.Now += TimeSpan.FromDays(1);
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-01", printer: "ELGIN i9"));

        var items = (await painel.GetAsync<TicketPage>("/api/chamados")).Items.ToDictionary(i => i.Number, i => i.RepeatCount);

        Assert.Equal(0, items[1]);
        Assert.Equal(1, items[2]);
    }

    [Fact]
    public async Task Chamado_traz_o_historico_da_mesma_maquina()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-01"));
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-02"));
        await painel.SendOkAsync(Reports.Make(machine: "CAIXA-01"));

        var detail = await painel.GetAsync<TicketDetail>("/api/chamados/3");

        Assert.Equal([1], detail.History.Select(h => h.Number));
    }

    [Fact]
    public async Task Chamado_que_nao_existe_e_404_e_rota_de_api_inexistente_nao_devolve_o_painel()
    {
        using var painel = new PainelFactory();
        using var http = painel.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/chamados/999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/nada-aqui")).StatusCode);
    }

    // ---------- trabalho do suporte ----------

    [Fact]
    public async Task Assumir_anotar_encerrar_e_reabrir_seguem_as_regras_e_ficam_registrados()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(FlowResult.NotResolved));

        var assumed = await Ok(painel.PostAsync("/api/chamados/1/assumir", new { technician = "Abner" }));
        Assert.Equal(SupportStatus.InProgress, assumed.Ticket.SupportStatus);
        Assert.Equal("Abner", assumed.Ticket.AssignedTo);

        await Ok(painel.PostAsync("/api/chamados/1/anotacoes", new { technician = "Abner", text = "Liguei para a loja." }));

        var noNote = await painel.PostAsync("/api/chamados/1/encerrar", new { technician = "Abner", note = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, noNote.StatusCode);

        var closed = await Ok(painel.PostAsync("/api/chamados/1/encerrar", new { technician = "Abner", note = "Atualizei o driver." }));
        Assert.Equal(SupportStatus.ClosedBySupport, closed.Ticket.SupportStatus);

        Assert.Equal(HttpStatusCode.Conflict, (await painel.PostAsync("/api/chamados/1/assumir", new { technician = "Ana" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await painel.PostAsync("/api/chamados/1/encerrar", new { technician = "Ana", note = "x" })).StatusCode);

        var reopened = await Ok(painel.PostAsync("/api/chamados/1/reabrir", new { technician = "Ana" }));
        Assert.Equal(SupportStatus.AwaitingSupport, reopened.Ticket.SupportStatus);
        Assert.Null(reopened.Ticket.AssignedTo);
        Assert.Equal(HttpStatusCode.Conflict, (await painel.PostAsync("/api/chamados/1/reabrir", new { technician = "Ana" })).StatusCode);

        Assert.Equal(
            [SupportEventKind.Assigned, SupportEventKind.Note, SupportEventKind.Closed, SupportEventKind.Reopened],
            reopened.Events.Select(e => e.Kind));
        Assert.Equal("Atualizei o driver.", reopened.Events[2].Text);
        Assert.Contains("atualizado:1", painel.Notifier.Sent);
    }

    [Fact]
    public async Task Chamado_fechado_pela_automacao_pode_ser_reaberto_e_assumido()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved));

        Assert.Equal(HttpStatusCode.Conflict, (await painel.PostAsync("/api/chamados/1/assumir", new { technician = "Abner" })).StatusCode);
        await Ok(painel.PostAsync("/api/chamados/1/reabrir", new { technician = "Abner" }));
        var assumed = await Ok(painel.PostAsync("/api/chamados/1/assumir", new { technician = "Abner" }));

        Assert.Equal(SupportStatus.InProgress, assumed.Ticket.SupportStatus);
    }

    [Fact]
    public async Task Sem_nome_do_tecnico_nada_muda()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make());

        var response = await painel.PostAsync("/api/chamados/1/assumir", new { technician = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(SupportStatus.AwaitingSupport, (await painel.GetAsync<TicketDetail>("/api/chamados/1")).Ticket.SupportStatus);
    }

    [Fact]
    public async Task Outro_tecnico_pode_assumir_um_chamado_em_atendimento_mas_o_mesmo_nao_assume_duas_vezes()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make());
        await Ok(painel.PostAsync("/api/chamados/1/assumir", new { technician = "Abner" }));

        Assert.Equal(HttpStatusCode.Conflict, (await painel.PostAsync("/api/chamados/1/assumir", new { technician = "Abner" })).StatusCode);
        var takenOver = await Ok(painel.PostAsync("/api/chamados/1/assumir", new { technician = "Ana" }));
        Assert.Equal("Ana", takenOver.Ticket.AssignedTo);
    }

    // ---------- resumo ----------

    [Fact]
    public async Task Resumo_separa_real_de_demonstracao_e_monta_o_grafico_por_dia()
    {
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved));
        await painel.SendOkAsync(Reports.Make(FlowResult.NotResolved));
        await painel.SendOkAsync(Reports.Make(FlowResult.Cancelled));
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, demo: true));
        await Ok(painel.PostAsync("/api/chamados/2/assumir", new { technician = "Abner" }));

        var summary = await painel.GetAsync<TicketSummary>("/api/chamados/resumo?demo=false");

        Assert.Equal(new Counters(3, 1, 0, 1, 0, 1), summary.Real);
        Assert.Equal(new Counters(1, 1, 0, 0, 0, 0), summary.Demo);
        Assert.Equal(14, summary.Daily.Count);
        var today = summary.Daily[^1];
        Assert.Equal(1, today.ResolvedAutomatically);
        Assert.Equal(1, today.Forwarded);
    }

    [Fact]
    public async Task Datas_contam_pelo_atendimento_e_a_ordem_continua_pela_chegada()
    {
        // O relógio do painel está em 23/11; o atendimento antigo ficou três dias na caixa de saída e chega por último.
        using var painel = new PainelFactory();
        await painel.SendOkAsync(Reports.Make(FlowResult.NotResolved, machine: "HOJE"));
        painel.Clock.Now += TimeSpan.FromMinutes(5);
        await painel.SendOkAsync(Reports.Make(FlowResult.NotResolved, machine: "ANTIGO",
            started: new DateTimeOffset(2026, 11, 20, 14, 0, 0, TimeSpan.Zero)));

        var all = await painel.GetAsync<TicketPage>("/api/chamados");
        var day20 = await painel.GetAsync<TicketPage>("/api/chamados?de=2026-11-20&ate=2026-11-20");
        var day23 = await painel.GetAsync<TicketPage>("/api/chamados?de=2026-11-23&ate=2026-11-23");
        var summary = await painel.GetAsync<TicketSummary>("/api/chamados/resumo?de=2026-11-20&ate=2026-11-23");

        Assert.Equal(["ANTIGO", "HOJE"], all.Items.Select(i => i.MachineName));
        Assert.Equal("ANTIGO", Assert.Single(day20.Items).MachineName);
        Assert.Equal("HOJE", Assert.Single(day23.Items).MachineName);
        Assert.Equal([1, 0, 0, 1], summary.Daily.Select(d => d.Forwarded));
    }

    // ---------- outros ----------

    [Fact]
    public async Task Clientes_e_ambiente_respondem_e_o_documento_openapi_descreve_a_api()
    {
        using var painel = new PainelFactory();

        var clients = await painel.GetAsync<List<ClientDto>>("/api/clientes");
        var environment = await painel.GetAsync<EnvironmentInfo>("/api/ambiente");
        using var http = painel.CreateClient();
        var openApi = await http.GetStringAsync("/openapi/v1.json");

        Assert.Equal(["Loja Dois", "Loja Um"], clients.Select(c => c.Name));   // em ordem alfabética
        Assert.False(environment.ListeningOnNetwork);
        Assert.Equal(30, environment.RepeatWindowDays);
        Assert.Contains("/api/chamados/{number}/encerrar", openApi);
        Assert.Contains("AwaitingSupport", openApi);
    }

    private static async Task<TicketDetail> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<TicketDetail>(PainelFactory.Json))!;
    }
}
