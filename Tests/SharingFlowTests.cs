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

    private sealed record Parts(GuidedShareServerFlow Flow, InMemorySharingSystem System, InMemoryUndoJournal Journal, CollectedEvents Log);

    private static Parts Build(FakeUserInteraction user, FixedNetworkInfo? info = null)
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        var table = KnowledgeTable.Default;
        var demo = DemoPrintingProvider.Create("tudo-ok")!;
        var flow = new GuidedShareServerFlow(
            demo, new DemoPrinterSharing(Printer, "Epson de Rede (demo)", "Microsoft Print to PDF"), info ?? new FixedNetworkInfo(), table,
            new SharingStepRunner(system, journal, table), new RemediationPipeline(new InMemoryAuditLog()),
            new ActionCatalog([new PrintTestPageAction(demo, demo)]), user);
        return new Parts(flow, system, journal, new CollectedEvents());
    }

    /// <summary>Escolhe a impressora, aceita o nome sugerido, confirma o compartilhamento e (por padrão) a liberação na rede.</summary>
    private static FakeUserInteraction Happy(bool releaseNetwork = true) =>
        new FakeUserInteraction().WillChoose(Printer, Use).WillConfirm(true, releaseNetwork, true).WillAnswerResolved(ResolutionAnswer.Worked);

    [Fact]
    public async Task Compartilha_libera_a_rede_e_entrega_o_cartao_sem_usuario_nem_senha()
    {
        var p = Build(Happy());

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal("printing.share-server", report.DiagnosticId);
        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.Contains("HP-LaserJet-demo", FlowAssert.Closed(report).Message);
        Assert.Equal(2 + KnowledgeTable.Default.ServerPackage.Count, report.Actions.Count);   // compartilhar + o pacote do servidor + a página de teste
        Assert.False(p.System.UserExists(SharingStepRunner.SupportAccountName));               // sem conta nova: o acesso é sem senha

        var card = Assert.Single(p.Log.Events.OfType<InfoCard>());
        Assert.Contains(card.Lines, l => l.Contains(@"\\SERVIDOR-DEMO\HP-LaserJet-demo"));
        Assert.Contains(card.Lines, l => l.Contains("192.168.0.234"));
        Assert.DoesNotContain(card.Lines, l => l.StartsWith("Senha") || l.StartsWith("Usuário"));
        Assert.Equal(KnowledgeTable.Default.ServerPackage.Count, p.Log.Events.OfType<StepExplained>().Count());
    }

    [Fact]
    public async Task A_liberacao_liga_rede_e_compartilhamento_em_todos_os_tipos_de_rede_e_desliga_so_a_protecao_por_senha()
    {
        var p = Build(Happy());

        await p.Flow.RunAsync(p.Log);

        Assert.Equal(SharingStepRunner.AllProfiles, p.System.GetFirewallGroupProfiles(SharingStepRunner.NetworkDiscoveryGroup));
        Assert.Equal(SharingStepRunner.AllProfiles, p.System.GetFirewallGroupProfiles(SharingStepRunner.FileAndPrinterSharingGroup));
        Assert.Equal(1, p.System.GetDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Lsa", "forceguest"));   // proteção por senha desligada
        Assert.True(p.System.IsGuestEnabled());
        Assert.Contains("FDResPub", p.System.StartedServices);
        Assert.Contains("LanmanServer", p.System.StartedServices);
        // E nada além disso: nem RPC, nem conta, nem assinatura SMB.
        Assert.Null(p.System.GetDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Print", "RpcAuthnLevelPrivacyEnabled"));
        Assert.DoesNotContain(p.Journal.Entries, e => e.Kind == "user");
    }

    [Fact]
    public async Task O_que_o_servidor_liberou_e_restaurado_pelo_diario()
    {
        var p = Build(Happy());
        await p.Flow.RunAsync(p.Log);

        var result = await SharingRestorer.RestoreAsync(p.Journal, p.System, KnowledgeTable.Default, default);

        Assert.Empty(result.Failures);
        Assert.Equal(0, p.System.GetFirewallGroupProfiles(SharingStepRunner.NetworkDiscoveryGroup));
        Assert.Equal(0, p.System.GetFirewallGroupProfiles(SharingStepRunner.FileAndPrinterSharingGroup));
        Assert.Null(p.System.GetDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Lsa", "forceguest"));
        Assert.False(p.System.IsGuestEnabled());
        Assert.DoesNotContain(p.Journal.Entries, e => e.IsActive);
    }

    [Fact]
    public async Task O_relatorio_do_servidor_nao_guarda_ip()
    {
        var p = Build(Happy());

        var report = await p.Flow.RunAsync(p.Log);
        var json = ReportSerializer.Serialize(report);

        Assert.DoesNotContain("192.168.0.234", json);
        Assert.Contains("SERVIDOR-DEMO", json);   // o nome do computador servidor entra, como combinado
    }

    [Fact]
    public async Task Sem_aceitar_a_liberacao_so_compartilha_e_nao_muda_rede_nem_senha()
    {
        var p = Build(Happy(releaseNetwork: false));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
        Assert.Equal(2, report.Actions.Count);   // compartilhar + a página de teste: a liberação da rede não foi aplicada
        Assert.Empty(p.Journal.Entries);
        Assert.Equal(0, p.System.GetFirewallGroupProfiles(SharingStepRunner.NetworkDiscoveryGroup));
    }

    [Fact]
    public async Task Sempre_mostra_a_lista_de_impressoras_com_as_virtuais_marcadas()
    {
        var user = new FakeUserInteraction().WillChoose(Printer).WillChoose((string?)null);
        var p = Build(user);

        await p.Flow.RunAsync(p.Log);

        var offered = user.Offered[0];
        Assert.Contains("HP LaserJet (demo)", offered);
        Assert.Contains("Epson de Rede (demo)", offered);
        Assert.Contains("Microsoft Print to PDF (virtual)", offered);   // a virtual aparece, marcada, e não só as físicas
    }

    [Fact]
    public async Task Mesmo_com_uma_fila_so_pergunta_qual_e_cancelar_nao_altera_nada()
    {
        var user = new FakeUserInteraction().WillChoose((string?)null);
        var onlyVirtual = DemoPrintingProvider.Create("sem-impressora")!;
        var system = new InMemorySharingSystem();
        var flow = new GuidedShareServerFlow(
            onlyVirtual, new DemoPrinterSharing("Microsoft Print to PDF"), new FixedNetworkInfo(), KnowledgeTable.Default,
            new SharingStepRunner(system, new InMemoryUndoJournal(), KnowledgeTable.Default), new RemediationPipeline(new InMemoryAuditLog()),
            new ActionCatalog([new PrintTestPageAction(onlyVirtual, onlyVirtual)]), user);

        var report = await flow.RunAsync(new CollectedEvents());

        Assert.Equal(["Microsoft Print to PDF (virtual)"], Assert.Single(user.Offered));   // uma fila só, e ainda assim a pessoa escolhe
        Assert.Equal(FlowResult.Cancelled, FlowAssert.Closed(report).Result);
        Assert.Empty(report.Actions);
    }

    [Fact]
    public async Task Sugere_o_nome_e_a_pessoa_pode_digitar_outro()
    {
        var user = new FakeUserInteraction().WillChoose(Printer, Other).WillType("Etiquetas Caixa 1").WillConfirm(true, false, true).WillAnswerResolved(ResolutionAnswer.Worked);
        var p = Build(user);

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Contains("HP-LaserJet-demo", user.Offered.Count == 2 ? user.Questions[1] : "");   // a pergunta mostrou o nome sugerido
        Assert.Contains("Etiquetas Caixa 1", FlowAssert.Closed(report).Message);                 // e o nome digitado foi o usado
        Assert.Contains(p.Log.Events.OfType<InfoCard>().Single().Lines, l => l.Contains(@"\\SERVIDOR-DEMO\Etiquetas Caixa 1"));
    }

    [Fact]
    public async Task Nome_que_o_windows_nao_aceita_pede_de_novo_e_depois_de_tres_erros_fica_o_sugerido()
    {
        var user = new FakeUserInteraction().WillChoose(Printer, Other).WillType("a/b", "c:d", "e*f").WillConfirm(true, false, true).WillAnswerResolved(ResolutionAnswer.Worked);
        var p = Build(user);

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(3, user.TextPrompts.Count);
        Assert.Equal(3, p.Log.Events.OfType<Narration>().Count(n => n.Message.Contains("Esse nome não vale")));
        Assert.Contains("HP-LaserJet-demo", FlowAssert.Closed(report).Message);
    }

    [Fact]
    public async Task Servidor_sempre_propoe_um_teste_e_o_fechamento_depende_da_resposta()
    {
        var worked = Build(Happy());
        var reportWorked = await worked.Flow.RunAsync(worked.Log);
        Assert.Equal((FlowResult.Resolved, ClosingBasis.UserAnswer), (FlowAssert.Closed(reportWorked).Result, FlowAssert.Closed(reportWorked).Basis));
        Assert.Contains("a página de teste saiu", FlowAssert.Closed(reportWorked).Message);

        var failed = Build(new FakeUserInteraction().WillChoose(Printer, Use).WillConfirm(true, false, true).WillAnswerResolved(ResolutionAnswer.StillNotWorking));
        var reportFailed = await failed.Flow.RunAsync(failed.Log);
        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(reportFailed).Result);   // compartilhou, mas não imprime aqui: não está resolvido
        Assert.Contains("confira a impressora", FlowAssert.Closed(reportFailed).Message);

        var unsure = Build(new FakeUserInteraction().WillChoose(Printer, Use).WillConfirm(true, false, true).WillAnswerResolved(ResolutionAnswer.CannotTest));
        var reportUnsure = await unsure.Flow.RunAsync(unsure.Log);
        Assert.Equal(ClosingBasis.ObjectiveVerification, FlowAssert.Closed(reportUnsure).Basis);
    }

    [Fact]
    public async Task Servidor_com_pagina_de_teste_recusada_ainda_pede_um_teste_manual()
    {
        var user = new FakeUserInteraction().WillChoose(Printer, Use).WillConfirm(true, false, false).WillAnswerResolved(ResolutionAnswer.Worked);
        var p = Build(user);

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Contains("Faça um teste de impressão aqui", user.Questions.Last());   // não saiu página, mas ainda há um teste a fazer
        Assert.Equal(ClosingBasis.UserAnswer, FlowAssert.Closed(report).Basis);
        Assert.Contains("impressão de teste saiu", FlowAssert.Closed(report).Message);
    }

    [Fact]
    public async Task Cancelar_na_pergunta_do_nome_encerra_sem_alterar_nada()
    {
        var p = Build(new FakeUserInteraction().WillChoose(Printer, Other).WillType((string?)null));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.Cancelled, FlowAssert.Closed(report).Result);
        Assert.Empty(report.Actions);
    }

    [Fact]
    public async Task Recusar_o_compartilhamento_cancela_sem_alterar_nada()
    {
        var p = Build(new FakeUserInteraction().WillChoose(Printer, Use).WillConfirm(false));

        var report = await p.Flow.RunAsync(p.Log);

        Assert.Equal(FlowResult.Cancelled, FlowAssert.Closed(report).Result);
        Assert.Empty(p.Journal.Entries);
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
