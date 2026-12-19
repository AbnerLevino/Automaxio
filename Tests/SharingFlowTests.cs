using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Sharing;
using AutomationPlatform.Engine;
using AutomationPlatform.Platform.Windows;

namespace AutomationPlatform.Tests;

internal sealed class CollectedEvents : IProgress<GuidedEvent>
{
    public List<GuidedEvent> Events { get; } = [];
    public void Report(GuidedEvent value) => Events.Add(value);
    public IEnumerable<string> Spoken => Events.OfType<Narration>().Select(n => n.Message);
}

public class GuidedConnectFlowTests
{
    private const string Password = "Senha#Secreta9";
    private const string Unknown = "unknown";

    private sealed record Parts(
        GuidedConnectFlow Flow, InMemorySharingSystem System, InMemoryUndoJournal Journal, DemoNetworkProbe Probe,
        FakeUserInteraction User, CollectedEvents Log);

    private static Parts Build(string scenario, FakeUserInteraction user, ISharedPrinterNetwork? network = null, TimeSpan? timeout = null)
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        var table = KnowledgeTable.Default;
        var probe = new DemoNetworkProbe();
        var demo = DemoPrintingProvider.Create("tudo-ok")!;
        var flow = new GuidedConnectFlow(
            network ?? new DemoSharingNetwork(system, scenario), new FixedNetworkInfo(), table, context => new RulesTablePolicy(table, context),
            (server, credentials) => new SharingStepRunner(system, journal, table, null, server, credentials),
            new ActionCatalog([new PrintTestPageAction(demo, demo)]), new RemediationPipeline(new InMemoryAuditLog()),
            _ => "HP LaserJet (demo)", probe, system, user, connectTimeout: timeout);
        return new Parts(flow, system, journal, probe, user, new CollectedEvents());
    }

    private static IEnumerable<ConnectAttempt> Attempts(DiagnosticReport report) =>
        report.Timeline.Select(SharingTimeline.TryParse).OfType<ConnectAttempt>();

    private static string Code(ServerMode mode) => new ConnectionCode(
        "SERVIDOR", ["192.168.0.234"], "ELGIN-I7", mode, 26100, "Professional", [], DateTimeOffset.UnixEpoch).Encode();

    private static FakeUserInteraction Typed(string address, params string[] choices) =>
        new FakeUserInteraction().WillType(address).WillChoose(choices.Length == 0 ? [Unknown] : choices);

    [Fact]
    public async Task Antes_de_tentar_liga_a_rede_do_cliente_e_conecta()
    {
        var p = Build("conecta", Typed("SERVIDOR").WillConfirm(true, true).WillAnswerResolved(ResolutionAnswer.Worked));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.Equal(SharingStepRunner.AllProfiles, p.System.GetFirewallGroupProfiles(SharingStepRunner.FileAndPrinterSharingGroup));
        Assert.True(Assert.Single(Attempts(report)).Connected);
        Assert.False(p.System.IsGuestEnabled());   // só a ativação da rede: o resto é do servidor
    }

    [Fact]
    public async Task Rede_ja_ligada_nao_pergunta_e_recusar_nao_encerra()
    {
        var refused = Build("conecta", Typed("SERVIDOR").WillConfirm(false, true).WillAnswerResolved(ResolutionAnswer.Worked));

        var report = await refused.Flow.RunAsync(refused.Log);

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.Empty(refused.Journal.Entries);
    }

    [Fact]
    public async Task Com_o_codigo_nao_pergunta_o_modo_e_o_relatorio_leva_o_contexto()
    {
        var p = Build("conecta", new FakeUserInteraction().WillType(Code(ServerMode.NoPassword)).WillConfirm(true, true)
            .WillAnswerResolved(ResolutionAnswer.Worked));

        var report = await p.Flow.RunAsync(p.Log);

        var data = report.Timeline.Single(e => e.Data?.GetValueOrDefault("type") == SharingTimeline.AttemptType).Data!;
        Assert.Equal(("no-password", "26100", "true"), (data["mode"], data["serverBuild"], data["port445"]));
        Assert.DoesNotContain("192.168.0.234", ReportSerializer.Serialize(report));
    }

    [Fact]
    public async Task Nome_que_nao_resolve_usa_o_ip_do_codigo_em_silencio()
    {
        var p = Build("conecta", new FakeUserInteraction().WillType(Code(ServerMode.NoPassword)).WillConfirm(true, true)
            .WillAnswerResolved(ResolutionAnswer.Worked));
        p.Probe.NameWorks = false;

        var report = await p.Flow.RunAsync(p.Log);

        var note = report.Timeline.Single(e => e.Data?.GetValueOrDefault("type") == "connect-probe").Data!;
        Assert.Equal("true", note["usedIp"]);
        Assert.DoesNotContain("192.168.0.234", ReportSerializer.Serialize(report));
    }

    [Fact]
    public async Task Porta_fechada_e_cancelar_nao_altera_nada()
    {
        var p = Build("conecta", new FakeUserInteraction().WillType("SERVIDOR").WillChoose(Unknown, "cancel"));
        p.Probe.PortWorks = false;

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Empty(p.Journal.Entries);
        Assert.Empty(Attempts(report));
    }

    [Fact]
    public async Task Bloqueio_de_convidado_explica_aplica_o_grupo_e_conecta()
    {
        var user = Typed("SERVIDOR").WillConfirm(true, true, true).WillAnswerResolved(ResolutionAnswer.Worked);
        var p = Build("rodada2", user);

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.Contains("vai barrar o compartilhamento", user.Confirmed[1].Text);
        var attempts = Attempts(report).ToList();
        Assert.Equal([SharingTimeline.Initial, SharingTimeline.Targeted], attempts.Select(a => a.Phase));
        Assert.Equal(["K4"], attempts[1].Groups);
    }

    [Fact]
    public async Task Erro_desconhecido_vai_ao_pacote_e_a_senha_digitada_nao_vai_ao_relatorio()
    {
        var user = new FakeUserInteraction().WillType("192.168.0.234", Password).WillChoose(Unknown)
            .WillConfirm(true, true, true).WillAnswerResolved(ResolutionAnswer.Worked);
        var p = Build("pacote", user);

        var report = await p.Flow.RunAsync(p.Log);
        var json = ReportSerializer.Serialize(report);

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.Equal(@"192.168.0.234\automaxion-print", p.System.Credentials["192.168.0.234"].User);
        Assert.DoesNotContain(Password, json);
        Assert.DoesNotContain("192.168.0.234", json);
        Assert.Single(user.TextPrompts, t => t.Secret);
    }

    [Fact]
    public async Task Problema_no_servidor_orienta_e_so_aplica_a_rede_do_cliente()
    {
        var p = Build("falha", new FakeUserInteraction().WillType("SERVIDOR").WillChoose(Unknown, "retry", "stop").WillConfirm(true));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Contains("computador da impressora", FlowAssert.Closed(report).Message);
        Assert.Equal(2, Attempts(report).Count());
        Assert.All(p.Journal.Entries, e => Assert.Contains(e.Kind, new[] { "firewall", "service" }));
    }

    [Theory]
    [InlineData("erro-lado-servidor", 0x43)]
    [InlineData("named-pipe-sem-servidor-preparado", 0x709)]
    public async Task Demonstracao_de_erro_no_servidor_orienta_e_conecta_depois_de_tentar_de_novo(string scenario, int error)
    {
        var p = Build(scenario, Typed("SERVIDOR", Unknown, "retry").WillConfirm(true, true).WillAnswerResolved(ResolutionAnswer.Worked));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.Equal(error, Attempts(report).First().ErrorCode);
    }

    private sealed class Hanging : ISharedPrinterNetwork
    {
        public Task<ShareListResult> ListPrintersAsync(string server, CancellationToken cancellationToken) =>
            Task.FromResult(new ShareListResult(["X"]));
        public Task<ConnectionResult> ConnectAsync(string uncPath, CancellationToken cancellationToken) =>
            new TaskCompletionSource<ConnectionResult>().Task;
    }

    [Fact]
    public async Task Conexao_que_nao_volta_vira_tempo_esgotado_e_orienta_o_servidor_sem_mexer_no_cliente()
    {
        // O tempo esgotado é do lado do servidor/rede: orienta e pergunta se tenta de novo; nunca oferece o pacote do cliente.
        var p = Build("conecta", Typed("SERVIDOR", Unknown, "stop").WillConfirm(false), new Hanging(), TimeSpan.FromMilliseconds(20));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(0x5B4, Assert.Single(Attempts(report)).ErrorCode);
        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Null(p.System.GetDword(@"HKLM\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters", "AllowInsecureGuestAuth"));
    }

    [Fact]
    public async Task Cancelar_no_endereco_e_endereco_invalido_nao_tentam_conectar()
    {
        var cancelled = Build("conecta", new FakeUserInteraction().WillType((string?)null));
        var invalid = Build("conecta", new FakeUserInteraction().WillType("a b", "AMX1:lixo", "|||"));

        var first = await cancelled.Flow.RunAsync(cancelled.Log);
        var second = await invalid.Flow.RunAsync(invalid.Log);

        Assert.Equal(FlowResult.Cancelled, FlowAssert.Closed(first).Result);
        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(second).Result);
        Assert.Empty(Attempts(second));
        Assert.Contains(invalid.Log.Spoken, m => m.Contains("código está incompleto"));
    }

    [Fact]
    public async Task Abandono_devolve_o_que_ja_aconteceu()
    {
        var p = Build("rodada2", Typed("SERVIDOR").WillConfirm(false, false));
        await p.Flow.RunAsync(p.Log);

        var abandoned = p.Flow.AbandonedReport("Sem resposta.");

        Assert.Equal(FlowResult.Abandoned, FlowAssert.Closed(abandoned).Result);
        Assert.NotEmpty(abandoned.Timeline);
    }
}

public class GuidedShareServerFlowTests
{
    private const string Printer = "HP LaserJet (demo)";
    private const string Use = "use";
    private const string Other = "other";
    private const string NoPassword = "no-password";
    private const string Account = "account";
    private const string LsaKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Lsa";
    private const string PrintKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Print";

    private sealed record Parts(
        GuidedShareServerFlow Flow, InMemorySharingSystem System, InMemoryUndoJournal Journal, DemoNetworkProbe Probe, CollectedEvents Log);

    private static Parts Build(FakeUserInteraction user)
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        var table = KnowledgeTable.Default;
        var demo = DemoPrintingProvider.Create("tudo-ok")!;
        var sharing = new DemoPrinterSharing(Printer, "Epson de Rede (demo)", "Microsoft Print to PDF");
        var probe = new DemoNetworkProbe();
        var flow = new GuidedShareServerFlow(
            demo, sharing, new FixedNetworkInfo(), table, new SharingStepRunner(system, journal, table),
            new RemediationPipeline(new InMemoryAuditLog()), new ActionCatalog([new PrintTestPageAction(demo, demo)]),
            probe, system, journal, new DemoSharingNetwork(system, "conecta", sharing), user);
        return new Parts(flow, system, journal, probe, new CollectedEvents());
    }

    /// <summary>Impressora, nome sugerido, modo, confirmações (compartilhar, preparo, página de teste) e encerrar.</summary>
    private static FakeUserInteraction Happy(string mode = NoPassword) =>
        new FakeUserInteraction().WillChoose(Printer, Use, mode, "done").WillConfirm(true, true, true).WillAnswerResolved(ResolutionAnswer.Worked);

    private static ConnectionCode Code(Parts p) =>
        ConnectionCode.TryDecode(p.Log.Events.OfType<InfoCard>().First().CopyText, KnowledgeTable.Default)!;

    [Fact]
    public async Task Sem_senha_aplica_rede_convidado_e_spooler_e_entrega_o_codigo_sem_senha()
    {
        var p = Build(Happy());

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.Equal(1, p.System.GetDword(LsaKey, "forceguest"));
        Assert.True(p.System.IsGuestEnabled());
        Assert.Equal(0, p.System.GetDword(PrintKey, "RpcAuthnLevelPrivacyEnabled"));
        Assert.Equal(SharingStepRunner.AllProfiles, p.System.GetFirewallGroupProfiles(SharingStepRunner.FileAndPrinterSharingGroup));
        Assert.Equal((1, 1), (p.System.SpoolerRestarts, p.System.ServerServiceRestarts));
        Assert.False(p.System.UserExists(SharingStepRunner.SupportAccountName));

        Assert.Single(p.Log.Events.OfType<InfoCard>());   // sem cartão de senha
        var code = Code(p);
        Assert.Equal((ServerMode.NoPassword, "HP-LaserJet-demo"), (code.Mode, code.Share));
        Assert.Contains("printing.share.rpc-privacy-off", code.Applied);
        Assert.Contains("printing.share.server-smb-signing-off", code.Applied);   // o servidor falso é 24H2 Pro
    }

    [Fact]
    public async Task Modo_conta_cria_a_conta_e_mostra_a_senha_em_cartao_separado_fora_do_relatorio()
    {
        var p = Build(Happy(Account));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.True(p.System.UserExists(SharingStepRunner.SupportAccountName));
        Assert.Equal(0, p.System.GetDword(LsaKey, "forceguest"));
        Assert.False(p.System.IsGuestEnabled());
        var cards = p.Log.Events.OfType<InfoCard>().ToList();
        Assert.Equal(2, cards.Count);
        var password = cards[1].CopyText!;
        var json = ReportSerializer.Serialize(report);
        Assert.DoesNotContain(password, json);
        Assert.DoesNotContain("192.168.0.234", json);
        Assert.DoesNotContain(password, string.Join('|', cards[0].Lines));
    }

    [Fact]
    public async Task Servidor_que_nao_exige_assinatura_nao_mexe_nela()
    {
        var p = Build(Happy());
        p.Probe.Info = new WindowsInfo(19045, "Professional");

        await p.Flow.RunAsync(p.Log);

        Assert.DoesNotContain("printing.share.server-smb-signing-off", Code(p).Applied);
    }

    [Fact]
    public async Task Conta_que_ja_existe_so_ganha_senha_nova_se_a_pessoa_quiser()
    {
        var p = Build(new FakeUserInteraction().WillChoose(Printer, Use, Account, "done")
            .WillConfirm(true, false, true, true).WillAnswerResolved(ResolutionAnswer.Worked));
        p.System.CreateUser(SharingStepRunner.SupportAccountName, "x");

        await p.Flow.RunAsync(p.Log);

        Assert.Equal(0, p.System.PasswordResets);
        Assert.Single(p.Log.Events.OfType<InfoCard>());
    }

    [Fact]
    public async Task O_compartilhamento_entra_no_historico_e_tudo_e_desfeito()
    {
        var p = Build(Happy());
        await p.Flow.RunAsync(p.Log);
        Assert.Contains(p.Journal.Entries, e => e.Kind == "share");

        var sharing = new DemoPrinterSharing(Printer);
        var result = await SharingRestorer.RestoreAsync(p.Journal, p.System, KnowledgeTable.Default, default, sharing);

        Assert.Empty(result.Failures);
        Assert.False(p.System.IsGuestEnabled());
        Assert.Equal(0, p.System.GetFirewallGroupProfiles(SharingStepRunner.FileAndPrinterSharingGroup));
    }

    [Fact]
    public async Task Recusar_o_preparo_encerra_como_nao_aplicado_e_sem_cartao()
    {
        var p = Build(new FakeUserInteraction().WillChoose(Printer, Use, NoPassword).WillConfirm(true, false));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Contains("NÃO foi aplicado", FlowAssert.Closed(report).Message);
        Assert.Empty(p.Log.Events.OfType<InfoCard>());
        Assert.Equal("share", Assert.Single(p.Journal.Entries).Kind);
    }

    [Fact]
    public async Task Porta_fechada_na_verificacao_para_antes_do_cartao()
    {
        var p = Build(new FakeUserInteraction().WillChoose(Printer, Use, NoPassword).WillConfirm(true, true));
        p.Probe.PortWorks = false;

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Contains("445", FlowAssert.Closed(report).Message);
        Assert.Empty(p.Log.Events.OfType<InfoCard>());
    }

    [Fact]
    public async Task Teste_que_nao_saiu_nao_entrega_o_cartao()
    {
        var p = Build(new FakeUserInteraction().WillChoose(Printer, Use, NoPassword).WillConfirm(true, true, true)
            .WillAnswerResolved(ResolutionAnswer.StillNotWorking));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Empty(p.Log.Events.OfType<InfoCard>());
    }

    [Fact]
    public async Task Reaplicar_o_preparo_nao_troca_a_senha()
    {
        var p = Build(new FakeUserInteraction().WillChoose(Printer, Use, Account, "redo", "done")
            .WillConfirm(true, true, true).WillAnswerResolved(ResolutionAnswer.Worked));

        await p.Flow.RunAsync(p.Log);

        Assert.Equal(0, p.System.PasswordResets);
        Assert.Equal(2, p.System.SpoolerRestarts);   // o do preparo e o do reaplicar, mesmo sem nada novo
        Assert.Contains("Preparo reaplicado e conferido. Tente conectar de novo lá.", p.Log.Spoken);
    }

    [Fact]
    public async Task Em_dominio_para_sem_alterar_nada()
    {
        var p = Build(new FakeUserInteraction().WillChoose("stop"));
        p.Probe.Domain = true;

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Empty(p.Journal.Entries);
        Assert.Empty(report.Actions);
    }

    [Fact]
    public async Task Sempre_mostra_a_lista_de_impressoras_com_as_virtuais_marcadas()
    {
        var user = new FakeUserInteraction().WillChoose((string?)null);
        var p = Build(user);

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Contains("Microsoft Print to PDF (virtual)", user.Offered[0]);
        Assert.Contains("Epson de Rede (demo)", user.Offered[0]);
        Assert.Equal(FlowResult.Cancelled, FlowAssert.Closed(report).Result);
        Assert.Empty(report.Actions);
    }

    [Fact]
    public async Task A_pessoa_pode_digitar_outro_nome_de_compartilhamento()
    {
        var user = new FakeUserInteraction().WillChoose(Printer, Other, NoPassword, "done").WillType("Etiquetas Caixa 1")
            .WillConfirm(true, true, true).WillAnswerResolved(ResolutionAnswer.Worked);
        var p = Build(user);

        await p.Flow.RunAsync(p.Log);

        Assert.Equal("Etiquetas Caixa 1", Code(p).Share);
    }

    [Fact]
    public async Task Nome_que_o_windows_nao_aceita_pede_de_novo_e_depois_de_tres_erros_fica_o_sugerido()
    {
        var user = new FakeUserInteraction().WillChoose(Printer, Other, NoPassword, "done").WillType("a/b", "c:d", "e*f")
            .WillConfirm(true, true, true).WillAnswerResolved(ResolutionAnswer.Worked);
        var p = Build(user);

        await p.Flow.RunAsync(p.Log);

        Assert.Equal(3, p.Log.Events.OfType<Narration>().Count(n => n.Message.Contains("Esse nome não vale")));
        Assert.Equal("HP-LaserJet-demo", Code(p).Share);
    }

    [Fact]
    public async Task Cancelar_na_pergunta_do_nome_ou_recusar_o_compartilhamento_nao_altera_nada()
    {
        var cancelled = Build(new FakeUserInteraction().WillChoose(Printer, Other).WillType((string?)null));
        var refused = Build(new FakeUserInteraction().WillChoose(Printer, Use).WillConfirm(false));

        var first = await cancelled.Flow.RunAsync(cancelled.Log);
        var second = await refused.Flow.RunAsync(refused.Log);

        Assert.Equal(FlowResult.Cancelled, FlowAssert.Closed(first).Result);
        Assert.Equal(FlowResult.Cancelled, FlowAssert.Closed(second).Result);
        Assert.Empty(cancelled.Journal.Entries);
        Assert.Empty(refused.Journal.Entries);
    }

    [Theory]
    [InlineData("Etiquetas Caixa 1", true)]
    [InlineData("HP-LaserJet-demo", true)]
    [InlineData("  Elgin i7  ", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("Caixa:1", false)]
    [InlineData("ponto.", false)]
    [InlineData("nome=1", false)]
    public void Nome_de_compartilhamento_e_validado(string text, bool valid) =>
        Assert.Equal(valid, SharingAddress.TryShareName(text, out _));

    [Fact]
    public void Nome_de_compartilhamento_com_mais_de_80_caracteres_e_recusado() =>
        Assert.False(SharingAddress.TryShareName(new string('a', 81), out _));
}

public class GuidedRestoreFlowTests
{
    private static GuidedRestoreFlow Build(InMemorySharingSystem system, InMemoryUndoJournal journal, FakeUserInteraction user) =>
        new(journal, system, KnowledgeTable.Default, user);

    [Fact]
    public async Task Sem_diario_nao_ha_o_que_desfazer()
    {
        var report = await Build(new InMemorySharingSystem(), new InMemoryUndoJournal(), new FakeUserInteraction()).RunAsync(new CollectedEvents());

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.Contains("nenhuma mudança", FlowAssert.Closed(report).Message);
    }

    [Fact]
    public async Task Restaurar_desfaz_o_que_a_automacao_fez()
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        await new SharingStepRunner(system, journal, KnowledgeTable.Default).ApplyAsync("printing.share.guest-account-on", default);

        var events = new CollectedEvents();
        var report = await Build(system, journal, new FakeUserInteraction().WillChoose("all").WillConfirm(true)).RunAsync(events);

        var card = events.Events.OfType<InfoCard>().First();
        Assert.Contains("Convidado desativado → ativo · ativa", Assert.Single(card.Lines));
        Assert.Contains("desfeita em", events.Events.OfType<InfoCard>().Last().Lines[0]);

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.False(system.IsGuestEnabled());
        Assert.NotNull(Assert.Single(journal.Entries).UndoneAtUtc);   // a linha fica, marcada como desfeita
    }

    [Fact]
    public async Task Recusar_a_restauracao_nao_muda_nada()
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        await new SharingStepRunner(system, journal, KnowledgeTable.Default).ApplyAsync("printing.share.guest-account-on", default);

        var user = new FakeUserInteraction().WillChoose("all", "exit").WillConfirm(false);
        var report = await Build(system, journal, user).RunAsync(new CollectedEvents());

        Assert.Equal(FlowResult.Cancelled, FlowAssert.Closed(report).Result);
        Assert.True(system.IsGuestEnabled());
        Assert.Single(journal.Entries);
    }
}

public class SharingHistoryFlowTests
{
    [Fact]
    public async Task Desfaz_so_a_linha_escolhida()
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        var runner = new SharingStepRunner(system, journal, KnowledgeTable.Default);
        await runner.ApplyAsync("printing.share.guest-account-on", default);
        await runner.ApplyAsync("printing.share.rpc-privacy-off", default);
        var user = new FakeUserInteraction().WillChoose(journal.Entries[0].Id.ToString(), "exit").WillConfirm(true);

        var report = await new GuidedRestoreFlow(journal, system, KnowledgeTable.Default, user).RunAsync(new CollectedEvents());

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.False(system.IsGuestEnabled());
        Assert.True(journal.Entries[1].IsActive);
    }
}

internal static class FlowAssert
{
    /// <summary>O fechamento do relatório; se o fluxo falhou por exceção, o teste mostra a mensagem em vez de um erro de referência nula.</summary>
    public static FlowClosing Closed(DiagnosticReport report)
    {
        Assert.True(report.Closing is not null, $"O fluxo não fechou: {report.ExecutionStatus} / {report.ErrorMessage}");
        return report.Closing!;
    }
}
