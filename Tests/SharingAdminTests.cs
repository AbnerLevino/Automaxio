using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Sharing;
using AutomationPlatform.Engine;
using AutomationPlatform.Platform.Windows;

namespace AutomationPlatform.Tests;

/// <summary>
/// O que o diário guarda quando o Windows recusa (falta de administrador) e como os fluxos avisam. Nasceu de um teste real: sem
/// administrador todo passo falhava, e o diário ficava com mudanças que nunca aconteceram.
/// </summary>
public class SharingDeniedWritesTests
{
    private static readonly string[] Steps =
    [
        "printing.share.rpc-privacy-off", "printing.share.guest-account-on", "printing.share.support-account",
        "printing.share.network-discovery-all", "printing.share.file-printer-sharing-all", "printing.share.password-protection-off"
    ];

    [Fact]
    public async Task Quando_o_windows_recusa_nenhuma_mudanca_fica_no_diario()
    {
        var system = new InMemorySharingSystem { DenyWrites = true };
        var journal = new InMemoryUndoJournal();
        var runner = new SharingStepRunner(system, journal, KnowledgeTable.Default);

        foreach (var step in Steps)
        {
            var result = await runner.ApplyAsync(step, default);
            Assert.False(result.Applied, step);
            Assert.Contains("não permitiu", result.Detail);
        }

        Assert.Empty(journal.Entries);   // nada mudou, então nada consta como feito
    }

    [Fact]
    public async Task Credencial_recusada_tambem_nao_fica_no_diario()
    {
        var system = new InMemorySharingSystem { DenyWrites = true };
        var journal = new InMemoryUndoJournal();
        var runner = new SharingStepRunner(system, journal, KnowledgeTable.Default, null, "SERVIDOR",
            _ => Task.FromResult<SharingCredential?>(new SharingCredential("u", "p")));

        var result = await runner.ApplyAsync("printing.share.credential-save", default);

        Assert.False(result.Applied);
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public async Task O_que_ja_mudou_antes_da_recusa_continua_no_diario()
    {
        // O servico muda e o firewall e recusado no meio do mesmo passo: so a parte que aconteceu pode constar.
        var system = new FailsOnFirewall();
        var journal = new InMemoryUndoJournal();
        var runner = new SharingStepRunner(system, journal, KnowledgeTable.Default);

        var result = await runner.ApplyAsync("printing.share.network-discovery-all", default);

        Assert.False(result.Applied);
        Assert.All(journal.Entries, e => Assert.Equal("service", e.Kind));
        Assert.Contains(journal.Entries, e => e.Name == "SSDPSRV");   // o serviço mudou de verdade e dá para desfazer
        Assert.DoesNotContain(journal.Entries, e => e.Kind == "firewall");
    }

    [Fact]
    public async Task Entrada_igual_de_outra_mudanca_nao_e_apagada_por_engano()
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        var runner = new SharingStepRunner(system, journal, KnowledgeTable.Default);
        await runner.ApplyAsync("printing.share.rpc-privacy-off", default);
        system.DenyWrites = true;

        await runner.ApplyAsync("printing.share.password-protection-off", default);

        Assert.Equal("printing.share.rpc-privacy-off", Assert.Single(journal.Entries).StepId);   // a anterior ficou
    }

    /// <summary>Um Windows em que os serviços mudam, mas o firewall recusa.</summary>
    private sealed class FailsOnFirewall : ISharingSystem
    {
        private readonly InMemorySharingSystem _inner = new();
        public int? GetDword(string key, string name) => _inner.GetDword(key, name);
        public void SetDword(string key, string name, int value) => _inner.SetDword(key, name, value);
        public void DeleteValue(string key, string name) => _inner.DeleteValue(key, name);
        public bool? IsGuestEnabled() => _inner.IsGuestEnabled();
        public void SetGuestEnabled(bool enabled) => _inner.SetGuestEnabled(enabled);
        public bool UserExists(string name) => _inner.UserExists(name);
        public void CreateUser(string name, string password) => _inner.CreateUser(name, password);
        public void DeleteUser(string name) => _inner.DeleteUser(name);
        public void WriteCredential(string target, string userName, string password) => _inner.WriteCredential(target, userName, password);
        public void DeleteCredential(string target) => _inner.DeleteCredential(target);
        public Task<bool> RestartSpoolerAsync(CancellationToken cancellationToken) => _inner.RestartSpoolerAsync(cancellationToken);
        public int GetFirewallGroupProfiles(string group) => _inner.GetFirewallGroupProfiles(group);
        public void SetFirewallGroupProfiles(string group, int enabledProfiles) => throw new UnauthorizedAccessException("acesso negado ao firewall");
        public int? GetServiceStartMode(string service) => _inner.GetServiceStartMode(service);
        public void SetServiceStartMode(string service, int mode) => _inner.SetServiceStartMode(service, mode);
        public void StartService(string service) => _inner.StartService(service);
        public void SetUserPassword(string name, string password) => _inner.SetUserPassword(name, password);
        public int ClearConnections(string server) => _inner.ClearConnections(server);
        public Task<bool> RestartServerServiceAsync(CancellationToken cancellationToken) => _inner.RestartServerServiceAsync(cancellationToken);
        public bool IsSpoolerRunning() => _inner.IsSpoolerRunning();
    }
}

public class SharingAdministratorWarningTests
{
    private const string Printer = "HP LaserJet (demo)";

    [Fact]
    public async Task Servidor_sem_administrador_avisa_logo_e_nao_pergunta_nada_nem_altera_nada()
    {
        var user = new FakeUserInteraction();   // qualquer pergunta quebraria o teste
        var table = KnowledgeTable.Default;
        var demo = DemoPrintingProvider.Create("tudo-ok")!;
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        var flow = new GuidedShareServerFlow(
            demo, new DemoPrinterSharing(Printer), new FixedNetworkInfo(), table, new SharingStepRunner(system, journal, table),
            new RemediationPipeline(new InMemoryAuditLog()), new ActionCatalog([]), new DemoNetworkProbe(), system, journal,
            new DemoSharingNetwork(system, "conecta"), user, isAdministrator: () => false);

        var report = await flow.RunAsync(new CollectedEvents());

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Contains("não está rodando como administrador", FlowAssert.Closed(report).Message);
        Assert.Contains("Executar como administrador", FlowAssert.Closed(report).Message);
        Assert.Contains("Nada foi alterado", FlowAssert.Closed(report).Message);
        Assert.Empty(user.Questions);
        Assert.Empty(journal.Entries);
        Assert.Empty(report.Actions);
    }

    [Fact]
    public async Task Servidor_como_administrador_segue_normalmente()
    {
        var user = new FakeUserInteraction().WillChoose(Printer, "use", "no-password", "done").WillConfirm(true, true, true)
            .WillAnswerResolved(ResolutionAnswer.Worked);
        var table = KnowledgeTable.Default;
        var demo = DemoPrintingProvider.Create("tudo-ok")!;
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        var sharing = new DemoPrinterSharing(Printer, "Epson de Rede (demo)", "Microsoft Print to PDF");
        var flow = new GuidedShareServerFlow(
            demo, sharing, new FixedNetworkInfo(), table, new SharingStepRunner(system, journal, table),
            new RemediationPipeline(new InMemoryAuditLog()), new ActionCatalog([new PrintTestPageAction(demo, demo)]),
            new DemoNetworkProbe(), system, journal, new DemoSharingNetwork(system, "conecta", sharing), user, isAdministrator: () => true);

        var report = await flow.RunAsync(new CollectedEvents());

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);
    }

    [Fact]
    public async Task Restaurar_sem_administrador_avisa_mas_sem_diario_nao_ha_o_que_restaurar()
    {
        var journal = new InMemoryUndoJournal();
        journal.Add(new JournalEntry("printing.share.rpc-privacy-off", "dword", @"HKLM\SYSTEM\CurrentControlSet\Control\Print", "RpcAuthnLevelPrivacyEnabled", null, null, DateTimeOffset.UnixEpoch));
        var flow = new GuidedRestoreFlow(journal, new InMemorySharingSystem(), KnowledgeTable.Default, new FakeUserInteraction(), isAdministrator: () => false);

        var report = await flow.RunAsync(new CollectedEvents());

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Contains("administrador", FlowAssert.Closed(report).Message);
        Assert.Single(journal.Entries);   // nada foi tocado

        var empty = new GuidedRestoreFlow(new InMemoryUndoJournal(), new InMemorySharingSystem(), KnowledgeTable.Default, new FakeUserInteraction(), isAdministrator: () => false);
        Assert.Contains("nenhuma mudança", FlowAssert.Closed(await empty.RunAsync(new CollectedEvents())).Message);
    }

    [Fact]
    public async Task Cliente_sem_administrador_tenta_conectar_e_so_avisa_na_hora_de_aplicar_ajustes()
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        var table = KnowledgeTable.Default;
        var demo = DemoPrintingProvider.Create("tudo-ok")!;
        var user = new FakeUserInteraction().WillType("SERVIDOR");   // nenhuma confirmação: o aviso vem antes
        var flow = new GuidedConnectFlow(
            new DemoSharingNetwork(system, "rodada2"), new FixedNetworkInfo(), table, new RulesTablePolicy(table),
            (server, credentials) => new SharingStepRunner(system, journal, table, null, server, credentials),
            new ActionCatalog([new PrintTestPageAction(demo, demo)]), new RemediationPipeline(new InMemoryAuditLog()),
            _ => Printer, user, isAdministrator: () => false);

        var report = await flow.RunAsync(new CollectedEvents());

        Assert.Equal(FlowResult.NotResolved, FlowAssert.Closed(report).Result);
        Assert.Contains("não está rodando como administrador", FlowAssert.Closed(report).Message);
        Assert.Empty(user.Confirmed);       // não pediu confirmação para algo que não ia conseguir fazer
        Assert.Empty(journal.Entries);
        Assert.Contains(report.Timeline, e => SharingTimeline.TryParse(e) is { Number: 1, Connected: false });   // a 1ª tentativa (só leitura) aconteceu e foi registrada
    }

    [Fact]
    public async Task Cliente_sem_administrador_que_conecta_de_primeira_nao_precisa_de_nada()
    {
        var system = new InMemorySharingSystem();
        var table = KnowledgeTable.Default;
        var demo = DemoPrintingProvider.Create("tudo-ok")!;
        var user = new FakeUserInteraction().WillType("SERVIDOR").WillConfirm(true).WillAnswerResolved(ResolutionAnswer.Worked);
        var flow = new GuidedConnectFlow(
            new DemoSharingNetwork(system, "conecta"), new FixedNetworkInfo(), table, new RulesTablePolicy(table),
            (server, credentials) => new SharingStepRunner(system, new InMemoryUndoJournal(), table, null, server, credentials),
            new ActionCatalog([new PrintTestPageAction(demo, demo)]), new RemediationPipeline(new InMemoryAuditLog()),
            _ => Printer, user, isAdministrator: () => false);

        var report = await flow.RunAsync(new CollectedEvents());

        Assert.Equal(FlowResult.Resolved, FlowAssert.Closed(report).Result);   // sem ajustes, administrador não faz falta
    }

    [Fact]
    public void A_demonstracao_nunca_exige_administrador()
    {
        Assert.True(Platform.Windows.Sharing.SharingComposition.CreateDemo("rodada2")!.IsAdministrator());
    }
}
