using System.Net;
using AutomationPlatform.Contracts;
using AutomationPlatform.Host.Desktop.Reporting;

namespace AutomationPlatform.Tests;

/// <summary>Envio dos relatórios ao painel: configuração, caixa de saída e o envio com servidor fora, recusas e reenvio.</summary>
public sealed class ReportDeliveryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "automaxion-testes", Guid.NewGuid().ToString("N"));

    public ReportDeliveryTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static DiagnosticReport Report(Guid? id = null, FlowResult result = FlowResult.NotResolved) => new()
    {
        ReportId = id ?? Guid.NewGuid(),
        DiagnosticId = "printing.not-printing",
        ExecutionStatus = ExecutionStatus.Completed,
        OverallStatus = OverallStatus.ProblemConfirmed,
        StartedAtUtc = DateTimeOffset.UnixEpoch,
        CompletedAtUtc = DateTimeOffset.UnixEpoch,
        Summary = "ok",
        Closing = new FlowClosing(result, ClosingBasis.None, "fim")
    };

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Servidor falso: responde com a fila de códigos programada (ou lança, para simular sem conexão) e anota os pedidos.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        public Queue<Func<HttpResponseMessage>> Replies { get; } = new();
        public List<(Uri Url, string? Key, string Body)> Requests { get; } = [];

        public FakeServer Reply(params HttpStatusCode[] codes)
        {
            foreach (var c in codes) Replies.Enqueue(() => new HttpResponseMessage(c));
            return this;
        }

        public FakeServer Offline(int times = 1)
        {
            for (var i = 0; i < times; i++) Replies.Enqueue(() => throw new HttpRequestException("sem conexão"));
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var key = request.Headers.TryGetValues(ReportUploader.KeyHeader, out var v) ? v.Single() : null;
            Requests.Add((request.RequestUri!, key, await request.Content!.ReadAsStringAsync(ct)));
            return Replies.Count > 0 ? Replies.Dequeue()() : new HttpResponseMessage(HttpStatusCode.InternalServerError);
        }
    }

    private static readonly ReportingConfig Config = new(new Uri("http://localhost:5180/"), "LOJA-01", "chave-01");
    private static readonly ReportOrigin Origin = new("LOJA-01", "CAIXA-01", "1.0.0", false);

    private (ReportOutbox Outbox, OutboxSender Sender, OutboxReportSink Sink, FakeServer Server, ManualClock Clock) Kit()
    {
        var clock = new ManualClock();
        var outbox = new ReportOutbox(_dir, clock);
        var server = new FakeServer();
        var sender = new OutboxSender(outbox, new ReportUploader(new HttpClient(server), Config), TimeSpan.FromMinutes(20));
        return (outbox, sender, new OutboxReportSink(outbox, sender, Origin), server, clock);
    }

    // ---------- configuração ----------

    [Fact]
    public void Sem_arquivo_e_sem_variaveis_o_envio_fica_desligado_sem_erro()
    {
        var config = DesktopConfig.Load(_dir, _ => null);

        Assert.Null(config.Reporting);
        Assert.Null(config.Problem);
        Assert.Equal(TimeSpan.FromMinutes(15), config.InactivityLimit);
    }

    [Fact]
    public void Arquivo_ao_lado_do_programa_liga_o_envio_e_variaveis_de_ambiente_tem_prioridade()
    {
        File.WriteAllText(Path.Combine(_dir, DesktopConfig.FileName),
            """{ "servidor": "http://localhost:5180", "cliente": "LOJA-01", "chave": "k", "inatividadeMinutos": 5 }""");

        var fromFile = DesktopConfig.Load(_dir, _ => null);
        var overridden = DesktopConfig.Load(_dir, n => n == "AUTOMAXION_CLIENTE" ? "LOJA-99" : null);

        Assert.Equal(new Uri("http://localhost:5180/"), fromFile.Reporting!.Server);
        Assert.Equal("LOJA-01", fromFile.Reporting.ClientCode);
        Assert.Equal(TimeSpan.FromMinutes(5), fromFile.InactivityLimit);
        Assert.Equal("LOJA-99", overridden.Reporting!.ClientCode);
    }

    [Theory]
    [InlineData("http://192.168.0.10:5180", "sem HTTPS")]
    [InlineData("ftp://localhost", "inválido")]
    public void Endereco_que_nao_e_seguro_ou_valido_desliga_o_envio_e_diz_por_que(string server, string expected)
    {
        var config = DesktopConfig.Load(_dir, n => n switch
        {
            "AUTOMAXION_SERVIDOR" => server, "AUTOMAXION_CLIENTE" => "C", "AUTOMAXION_CHAVE" => "k", _ => null
        });

        Assert.Null(config.Reporting);
        Assert.Contains(expected, config.Problem);
    }

    [Fact]
    public void Http_na_rede_so_com_a_opcao_de_desenvolvimento_e_https_na_rede_vale_sempre()
    {
        string? Env(string n, string server, bool dev) => n switch
        {
            "AUTOMAXION_SERVIDOR" => server, "AUTOMAXION_CLIENTE" => "C", "AUTOMAXION_CHAVE" => "k",
            "AUTOMAXION_DEV_HTTP" => dev ? "1" : null, _ => null
        };

        Assert.NotNull(DesktopConfig.Load(_dir, n => Env(n, "http://192.168.0.10:5180", dev: true)).Reporting);
        Assert.NotNull(DesktopConfig.Load(_dir, n => Env(n, "https://painel.local:7180", dev: false)).Reporting);
        Assert.NotNull(DesktopConfig.Load(_dir, n => Env(n, "http://127.0.0.1:5180", dev: false)).Reporting);
    }

    [Fact]
    public void Configuracao_pela_metade_e_avisada()
    {
        var config = DesktopConfig.Load(_dir, n => n == "AUTOMAXION_SERVIDOR" ? "http://localhost:5180" : null);

        Assert.Null(config.Reporting);
        Assert.Contains("incompleta", config.Problem);
    }

    // ---------- caixa de saída ----------

    [Fact]
    public void Relatorio_entregue_vai_para_a_caixa_antes_de_qualquer_envio_e_o_rascunho_some()
    {
        var (outbox, _, _, _, _) = Kit();
        var report = Report();

        outbox.SaveDraft(report);
        Assert.True(outbox.HasDraft(report.ReportId!.Value));
        Assert.Empty(outbox.Pending());

        outbox.Enqueue(report);

        Assert.False(outbox.HasDraft(report.ReportId.Value));
        Assert.Equal(report.ReportId, Assert.Single(outbox.Pending()).ReportId);
    }

    [Fact]
    public void Rascunho_atrasado_nao_volta_depois_que_o_atendimento_foi_entregue()
    {
        var (outbox, _, _, _, _) = Kit();
        var report = Report();

        outbox.Enqueue(report);
        outbox.SaveDraft(report);

        Assert.False(outbox.HasDraft(report.ReportId!.Value));
    }

    [Fact]
    public void Rascunho_parado_alem_do_limite_vira_relatorio_pronto_e_o_recente_continua_rascunho()
    {
        var (outbox, _, _, _, clock) = Kit();
        var old = Report();
        outbox.SaveDraft(old);
        clock.Now += TimeSpan.FromMinutes(30);
        var fresh = Report();
        outbox.SaveDraft(fresh);

        var promoted = outbox.PromoteStaleDrafts(TimeSpan.FromMinutes(20));

        Assert.Equal(1, promoted);
        Assert.Equal(old.ReportId, Assert.Single(outbox.Pending()).ReportId);
        Assert.True(outbox.HasDraft(fresh.ReportId!.Value));
    }

    // ---------- envio ----------

    [Fact]
    public async Task Envio_leva_a_chave_e_a_origem_e_tira_da_caixa_quando_o_servidor_confirma()
    {
        var (outbox, sender, sink, server, _) = Kit();
        server.Reply(HttpStatusCode.Created);
        var delivered = new List<Guid>();
        sender.Delivered += delivered.Add;
        var report = Report();

        outbox.Enqueue(sink.Stamp(report));
        await sender.SendPendingAsync(CancellationToken.None);

        var request = Assert.Single(server.Requests);
        Assert.Equal("http://localhost:5180/api/relatorios", request.Url.ToString());
        Assert.Equal("chave-01", request.Key);
        Assert.Equal(Origin, ReportSerializer.Deserialize(request.Body).Origin);
        Assert.Empty(outbox.Pending());
        Assert.Equal([report.ReportId!.Value], delivered);
    }

    [Fact]
    public async Task Sem_conexao_nada_se_perde_e_o_proximo_envio_entrega()
    {
        var (outbox, sender, _, server, _) = Kit();
        server.Offline().Reply(HttpStatusCode.Created, HttpStatusCode.Created);
        outbox.Enqueue(Report());
        outbox.Enqueue(Report());

        await sender.SendPendingAsync(CancellationToken.None);
        Assert.Equal(2, outbox.Pending().Count);
        Assert.Single(server.Requests);   // sem conexão, nem tenta o segundo

        await sender.SendPendingAsync(CancellationToken.None);
        Assert.Empty(outbox.Pending());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Chave_recusada_ou_servidor_com_problema_fica_para_depois(HttpStatusCode code)
    {
        var (outbox, sender, _, server, _) = Kit();
        server.Reply(code);
        outbox.Enqueue(Report());

        await sender.SendPendingAsync(CancellationToken.None);

        Assert.Single(outbox.Pending());
    }

    [Fact]
    public async Task Reenvio_que_o_servidor_ja_tinha_conta_como_entregue()
    {
        var (outbox, sender, _, server, _) = Kit();
        server.Reply(HttpStatusCode.OK);
        outbox.Enqueue(Report());

        await sender.SendPendingAsync(CancellationToken.None);

        Assert.Empty(outbox.Pending());
    }

    [Fact]
    public async Task Relatorio_recusado_pelo_servidor_ou_corrompido_sai_da_fila_e_fica_guardado_a_parte()
    {
        var (outbox, sender, _, server, _) = Kit();
        server.Reply(HttpStatusCode.BadRequest);
        outbox.Enqueue(Report());
        File.WriteAllText(Path.Combine(_dir, Guid.NewGuid().ToString("D") + ".json"), "{ isto não é json");

        await sender.SendPendingAsync(CancellationToken.None);

        Assert.Empty(outbox.Pending());
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_dir, "recusados")).Length);
    }

    [Fact]
    public async Task Rascunho_de_atendimento_que_morreu_e_enviado_como_abandonado()
    {
        var (outbox, sender, sink, server, clock) = Kit();
        server.Reply(HttpStatusCode.Created);
        sink.SaveDraft(Report(result: FlowResult.Abandoned));
        clock.Now += TimeSpan.FromHours(1);

        await sender.SendPendingAsync(CancellationToken.None);

        var sent = ReportSerializer.Deserialize(Assert.Single(server.Requests).Body);
        Assert.Equal(FlowResult.Abandoned, sent.Closing!.Result);
        Assert.Equal(Origin, sent.Origin);
    }

    /// <summary>Servidor lento: segura a resposta até o teste soltar.</summary>
    private sealed class SlowServer : HttpMessageHandler
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Arrived.TrySetResult();
            await Release.Task.WaitAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.Created);
        }
    }

    [Fact]
    public async Task Quem_pede_envio_durante_outro_envio_so_volta_depois_que_ele_termina()
    {
        var outbox = new ReportOutbox(_dir);
        var server = new SlowServer();
        var sender = new OutboxSender(outbox, new ReportUploader(new HttpClient(server), Config), TimeSpan.FromMinutes(20));
        outbox.Enqueue(Report());

        var first = sender.SendPendingAsync(CancellationToken.None);
        await server.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = sender.SendPendingAsync(CancellationToken.None);

        await Task.Delay(100);
        Assert.False(second.IsCompleted, "o segundo pedido não pode dizer que terminou enquanto o envio ainda roda");

        server.Release.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(outbox.Pending());
    }

    [Fact]
    public async Task Entregar_ao_destino_nao_espera_o_envio()
    {
        var (outbox, _, sink, server, _) = Kit();
        server.Offline(5);

        var submit = sink.SubmitAsync(Report(), CancellationToken.None);

        Assert.True(submit.IsCompleted);
        await Task.Delay(50);
        Assert.Single(outbox.Pending());
    }
}
