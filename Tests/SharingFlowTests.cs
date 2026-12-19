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

    private sealed record Parts(GuidedConnectFlow Flow, InMemorySharingSystem System, InMemoryUndoJournal Journal, FakeUserInteraction User, CollectedEvents Log);

    private static Parts Build(string scenario, FakeUserInteraction user)
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        var table = KnowledgeTable.Default;
        var demo = DemoPrintingProvider.Create("tudo-ok")!;
        var flow = new GuidedConnectFlow(
            new DemoSharingNetwork(system, scenario), new FixedNetworkInfo(), table, new RulesTablePolicy(table),
            (server, credentials) => new SharingStepRunner(system, journal, table, null, server, credentials),
            new ActionCatalog([new PrintTestPageAction(demo, demo)]), new RemediationPipeline(new InMemoryAuditLog()),
            _ => "HP LaserJet (demo)", user);
        return new Parts(flow, system, journal, user, new CollectedEvents());
    }

    private static IEnumerable<ConnectAttempt> Attempts(DiagnosticReport report) =>
        report.Timeline.Select(SharingTimeline.TryParse).OfType<ConnectAttempt>();

    [Fact]
    public async Task Conecta_de_primeira_nao_aplica_nada_e_fecha_pela_pagina_de_teste()
    {
        var p = Build("conecta", new FakeUserInteraction().WillType("SERVIDOR").WillConfirm(true).WillAnswerResolved(ResolutionAnswer.Worked));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal("printing.share-connect", report.DiagnosticId);
        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.Equal(ClosingBasis.UserAnswer, FlowAssert.Closed(report).Basis);
        var attempt = Assert.Single(Attempts(report));
        Assert.True(attempt.Connected);
        Assert.Empty(p.Journal.Entries);
        Assert.DoesNotContain(p.Log.Events, e => e is StepExplained);
    }

    [Fact]
    public async Task Conectou_mas_a_pagina_de_teste_foi_recusada_ainda_pede_um_teste_manual()
    {
        var user = new FakeUserInteraction().WillType("SERVIDOR").WillConfirm(false).WillAnswerResolved(ResolutionAnswer.Worked);
        var p = Build("conecta", user);

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Contains("Faça um teste de impressão por conta própria", user.Questions.Last());
        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.Equal(ClosingBasis.UserAnswer, FlowAssert.Closed(report).Basis);
    }

    [Fact]
    public async Task Conectou_e_a_pessoa_diz_que_o_teste_nao_saiu_nao_fecha_como_resolvido()
    {
        var p = Build("conecta", new FakeUserInteraction().WillType("SERVIDOR").WillConfirm(true).WillAnswerResolved(ResolutionAnswer.StillNotWorking));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
    }

    [Fact]
    public async Task Um_erro_conhecido_aplica_o_comando_do_erro_mostra_o_ver_mais_e_conecta()
    {
        var p = Build("rodada2", new FakeUserInteraction().WillType("SERVIDOR").WillConfirm(true, true).WillAnswerResolved(ResolutionAnswer.Worked));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        var attempts = Attempts(report).ToList();
        Assert.Equal([SharingTimeline.Initial, SharingTimeline.Targeted], attempts.Select(a => a.Phase));
        Assert.Equal(0x11B, attempts[0].ErrorCode);
        Assert.Equal(["printing.share.rpc-privacy-off", "printing.spooler.restart"], attempts[1].Applied);
        Assert.Equal(KnowledgeTable.Default.Version, attempts[1].TableVersion);

        // O "Ver mais" de cada comando que acabou de ser dado.
        var explained = p.Log.Events.OfType<StepExplained>().ToList();
        Assert.Equal(2, explained.Count);
        Assert.All(explained, e => Assert.False(string.IsNullOrWhiteSpace(e.Note.Why)));

        // O resultado de cada passo vem da conexão que veio depois dele.
        Assert.All(report.Actions.Where(a => a.ActionId.StartsWith("printing.share.") || a.ActionId == "printing.spooler.restart"),
            a => Assert.Equal(ActionStatus.Resolved, a.Status));
    }

    [Fact]
    public async Task Tres_erros_levam_ao_pacote_que_para_no_primeiro_passo_que_conecta()
    {
        // Confirmações: rodada 1, rodada 2, pacote, página de teste.
        var p = Build("pacote", new FakeUserInteraction().WillType("SERVIDOR").WillConfirm(true, true, true, true).WillAnswerResolved(ResolutionAnswer.Worked));

        var report = await p.Flow.RunAsync(p.Log);

        var attempts = Attempts(report).ToList();
        Assert.Equal([SharingTimeline.Initial, SharingTimeline.Targeted, SharingTimeline.Targeted, SharingTimeline.Package], attempts.Select(a => a.Phase));
        Assert.Equal([0x11B, 0xBCB, 0x5], attempts.Take(3).Select(a => a.ErrorCode!.Value));
        Assert.Equal(["printing.share.insecure-guest-on"], attempts[3].Applied);
        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
    }

    [Fact]
    public async Task Nunca_conecta_vira_nao_resolvido_com_o_ultimo_erro_e_o_aviso_de_restaurar()
    {
        var user = new FakeUserInteraction().WillType("SERVIDOR", "automaxion-print", Password).WillConfirm(true);
        var p = Build("falha", user);

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Contains("0x00000035", FlowAssert.Closed(report).Message);
        Assert.Contains("Restaurar proteções", FlowAssert.Closed(report).Message);
        Assert.Equal(1 + KnowledgeTable.Default.ClientPackage.Count, Attempts(report).Count());
        Assert.Equal(2, user.TextPrompts.Count(t => !t.Secret));   // o endereço e o usuário da conta
        Assert.Contains(user.TextPrompts, t => t.Secret);                  // a senha foi pedida como segredo
    }

    [Fact]
    public async Task A_senha_digitada_e_o_ip_nunca_vao_para_o_relatorio()
    {
        var p = Build("falha", new FakeUserInteraction().WillType("192.168.0.234", "automaxion-print", Password).WillConfirm(true));

        var report = await p.Flow.RunAsync(p.Log);
        var json = ReportSerializer.Serialize(report);

        Assert.DoesNotContain(Password, json);
        Assert.DoesNotContain("192.168.0.234", json);
        Assert.Contains("\"target\": \"ip\"", json);    // só o tipo do alvo, não o endereço
        Assert.Equal(Password, p.System.Credentials["192.168.0.234"].Password);   // mas o Windows recebeu a credencial
    }

    [Fact]
    public async Task O_nome_do_servidor_entra_no_relatorio_quando_foi_digitado_um_nome()
    {
        var p = Build("conecta", new FakeUserInteraction().WillType("SERVIDOR").WillConfirm(true).WillAnswerResolved(ResolutionAnswer.Worked));

        var report = await p.Flow.RunAsync(p.Log);

        var context = report.Timeline.Single(e => e.Data is { } d && d.GetValueOrDefault("type") == "connect-context");
        Assert.Equal("SERVIDOR", context.Data!["server"]);
        Assert.Equal("name", context.Data["target"]);
        Assert.Contains("Windows", context.Data["windows"]);
    }

    [Fact]
    public async Task Recusar_os_ajustes_nao_muda_nada()
    {
        var p = Build("rodada2", new FakeUserInteraction().WillType("SERVIDOR").WillConfirm(false));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Empty(p.Journal.Entries);
        Assert.Empty(report.Actions);
    }

    [Fact]
    public async Task Cancelar_na_pergunta_do_endereco_encerra_sem_alterar_nada()
    {
        var p = Build("rodada2", new FakeUserInteraction().WillType((string?)null));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.Cancelled, FlowAssert.Closed(report).Result);
        Assert.Empty(p.Journal.Entries);
    }

    [Fact]
    public async Task Endereco_invalido_tres_vezes_encerra_sem_tentar_conectar()
    {
        var p = Build("rodada2", new FakeUserInteraction().WillType("a b", "x;y", "|||"));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Empty(Attempts(report));
        Assert.Equal(3, p.Log.Spoken.Count(m => m.Contains("não parece válido")));
    }

    [Fact]
    public async Task Linha_do_tempo_nao_registra_o_que_a_pessoa_digitou()
    {
        var p = Build("conecta", new FakeUserInteraction().WillType("SERVIDOR").WillConfirm(true).WillAnswerResolved(ResolutionAnswer.Worked));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.DoesNotContain(report.Timeline, e => e.Kind == TimelineKind.Answer && e.Text == "SERVIDOR");
    }

    [Fact]
    public async Task Abandono_devolve_o_que_ja_aconteceu()
    {
        var p = Build("rodada2", new FakeUserInteraction().WillType("SERVIDOR").WillConfirm(false));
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

        var report = await Build(system, journal, new FakeUserInteraction().WillConfirm(true)).RunAsync(new CollectedEvents());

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

        var report = await Build(system, journal, new FakeUserInteraction().WillConfirm(false)).RunAsync(new CollectedEvents());

        Assert.Equal(FlowResult.Cancelled, FlowAssert.Closed(report).Result);
        Assert.True(system.IsGuestEnabled());
        Assert.Single(journal.Entries);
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
