using AutomationPlatform.Diagnostics.Printing.Sharing;
using AutomationPlatform.Platform.Windows.Sharing;

namespace AutomationPlatform.Tests;

public class SharingJournalSafetyTests
{
    private static JournalEntry Entry(string kind, string? key = null, string? name = null, int? previous = null, string? target = null) =>
        new("printing.share.x", kind, key, name, previous, target, DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task Restauracao_ignora_entrada_que_aponta_para_chave_que_nenhum_passo_muda()
    {
        var system = new InMemorySharingSystem();
        system.SetDword(@"HKLM\SYSTEM\CurrentControlSet\Services\SomeService", "Start", 2);
        var journal = new InMemoryUndoJournal();
        journal.Add(Entry("dword", @"HKLM\SYSTEM\CurrentControlSet\Services\SomeService", "Start", previous: 4));   // arquivo adulterado

        var result = await SharingRestorer.RestoreAsync(journal, system, KnowledgeTable.Default, default);

        Assert.Equal(0, result.Restored);
        Assert.Contains("desconhecida", Assert.Single(result.Failures));
        Assert.Equal(2, system.GetDword(@"HKLM\SYSTEM\CurrentControlSet\Services\SomeService", "Start"));   // nada foi gravado
        Assert.NotNull(Assert.Single(journal.Entries).Refusal);                                             // e a linha suspeita fica como recusada
    }

    [Fact]
    public async Task Restauracao_so_apaga_a_conta_que_o_proprio_programa_cria()
    {
        var system = new InMemorySharingSystem();
        system.CreateUser("administrador", "x");
        var journal = new InMemoryUndoJournal();
        journal.Add(Entry("user", name: "administrador"));

        await SharingRestorer.RestoreAsync(journal, system, KnowledgeTable.Default, default);

        Assert.True(system.UserExists("administrador"));
    }

    [Fact]
    public async Task Restauracao_ignora_tipo_de_entrada_desconhecido()
    {
        var journal = new InMemoryUndoJournal();
        journal.Add(Entry("comando", name: "format c:"));

        var result = await SharingRestorer.RestoreAsync(journal, new InMemorySharingSystem(), KnowledgeTable.Default, default);

        Assert.Equal(0, result.Restored);
        Assert.Single(result.Failures);
    }

    [Fact]
    public void Todo_valor_de_registro_que_um_passo_grava_e_reconhecido_pela_restauracao()
    {
        Assert.True(SharingStepRunner.IsKnownRegistryValue(@"HKLM\SYSTEM\CurrentControlSet\Control\Print", "RpcAuthnLevelPrivacyEnabled"));
        Assert.True(SharingStepRunner.IsKnownRegistryValue(@"hklm\software\policies\microsoft\windows nt\printers\pointandprint", "RestrictDriverInstallationToAdministrators"));
        Assert.False(SharingStepRunner.IsKnownRegistryValue(@"HKLM\SYSTEM\CurrentControlSet\Control\Print", "Outro"));
        Assert.False(SharingStepRunner.IsKnownRegistryValue(null, null));
    }
}

public class SharingSafeDirectionTests
{
    private const string PrintKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Print";
    private const string Discovery = SharingStepRunner.NetworkDiscoveryGroup;

    private static async Task<SharingRestorer.Result> Restore(InMemorySharingSystem system, JournalEntry entry)
    {
        var journal = new InMemoryUndoJournal();
        journal.Add(entry);
        return await SharingRestorer.RestoreAsync(journal, system, KnowledgeTable.Default, default);
    }

    private static JournalEntry Line(string step, string kind, string? key, string? name, int? previous) =>
        new(step, kind, key, name, previous, null, DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task Linha_adulterada_nao_grava_no_registro_um_valor_menos_seguro()
    {
        var system = new InMemorySharingSystem();
        system.SetDword(PrintKey, "RpcAuthnLevelPrivacyEnabled", 1);

        var result = await Restore(system, Line("printing.share.rpc-privacy-off", "dword", PrintKey, "RpcAuthnLevelPrivacyEnabled", 0));

        Assert.Contains("reduziria a proteção", Assert.Single(result.Failures));
        Assert.Equal(1, system.GetDword(PrintKey, "RpcAuthnLevelPrivacyEnabled"));
    }

    [Fact]
    public async Task Linha_adulterada_nao_liga_o_convidado()
    {
        var system = new InMemorySharingSystem();

        var result = await Restore(system, Line("printing.share.guest-account-on", "guest", null, null, 1));

        Assert.Equal(0, result.Restored);
        Assert.False(system.IsGuestEnabled());
    }

    [Fact]
    public async Task Firewall_so_pode_ser_desligado_pelo_desfazer()
    {
        var system = new InMemorySharingSystem();
        system.SetFirewallGroupProfiles(Discovery, 2);

        var result = await Restore(system, Line("printing.share.network-discovery-all", "firewall", null, Discovery, SharingStepRunner.AllProfiles));

        Assert.Equal(0, result.Restored);
        Assert.Equal(2, system.GetFirewallGroupProfiles(Discovery));
    }

    [Fact]
    public async Task Servico_nao_volta_para_um_modo_que_expoe_mais()
    {
        var system = new InMemorySharingSystem();   // SSDPSRV começa desativado (4)

        var result = await Restore(system, Line("printing.share.network-discovery-all", "service", null, "SSDPSRV", 2));

        Assert.Equal(0, result.Restored);
        Assert.Equal(4, system.GetServiceStartMode("SSDPSRV"));
    }

    [Fact]
    public async Task Desfazer_uma_linha_so_deixa_as_outras_ativas()
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        var runner = new SharingStepRunner(system, journal, KnowledgeTable.Default);
        await runner.ApplyAsync("printing.share.guest-account-on", default);
        await runner.ApplyAsync("printing.share.rpc-privacy-off", default);

        var result = await SharingRestorer.RestoreAsync(journal, system, KnowledgeTable.Default, default, only: journal.Entries[0].Id);

        Assert.Equal(1, result.Restored);
        Assert.False(system.IsGuestEnabled());
        Assert.Equal(0, system.GetDword(PrintKey, "RpcAuthnLevelPrivacyEnabled"));
        Assert.True(journal.Entries[1].IsActive);
    }

    [Fact]
    public async Task Ligar_a_protecao_por_senha_nao_se_desfaz_e_nao_conta_como_falha()
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        await new SharingStepRunner(system, journal, KnowledgeTable.Default).ApplyAsync("printing.share.password-protection-on", default);

        var result = await SharingRestorer.RestoreAsync(journal, system, KnowledgeTable.Default, default);

        Assert.Empty(result.Failures);
        Assert.Equal(0, result.Restored);
        Assert.Equal(0, system.GetDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Lsa", "forceguest"));
        Assert.True(Assert.Single(journal.Entries).IsActive);
    }

    [Fact]
    public async Task Compartilhamento_e_desligado_pelo_historico()
    {
        var sharing = new DemoPrinterSharing("HP");
        await sharing.EnableAsync("HP", "hp", default);
        var journal = new InMemoryUndoJournal();
        journal.Add(Line("printing.share.enable", "share", null, "HP", 0));

        await SharingRestorer.RestoreAsync(journal, new InMemorySharingSystem(), KnowledgeTable.Default, default, sharing);

        Assert.False((await sharing.GetAsync("HP", default))!.Shared);
    }
}

public class FileUndoJournalTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "automaxion-teste-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_folder, "diario.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void O_diario_sobrevive_a_um_novo_objeto_como_se_o_programa_tivesse_fechado()
    {
        new FileUndoJournal(FilePath).Add(new JournalEntry("printing.share.rpc-privacy-off", "dword", "k", "n", 1, null, DateTimeOffset.UnixEpoch));

        var entries = new FileUndoJournal(FilePath).Entries;

        var entry = Assert.Single(entries);
        Assert.Equal(("printing.share.rpc-privacy-off", 1), (entry.StepId, entry.Previous));
    }

    [Fact]
    public void Sem_arquivo_o_diario_esta_vazio()
    {
        Assert.Empty(new FileUndoJournal(FilePath).Entries);
    }

    [Fact]
    public void Arquivo_estragado_nao_restaura_nada_em_vez_de_restaurar_errado()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ isso nao e um diario");

        Assert.Empty(new FileUndoJournal(FilePath).Entries);
    }

    [Fact]
    public void Arquivo_estragado_e_guardado_a_parte_e_nao_e_sobrescrito()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ isso nao e um diario");

        new FileUndoJournal(FilePath).Add(new JournalEntry("a", "guest", null, null, 0, null, DateTimeOffset.UnixEpoch));

        var saved = Assert.Single(Directory.GetFiles(_folder, "diario.json.corrompido-*"));
        Assert.Equal("{ isso nao e um diario", File.ReadAllText(saved));
    }

    [Fact]
    public void Substituir_regrava_so_o_que_sobrou()
    {
        var journal = new FileUndoJournal(FilePath);
        journal.Add(new JournalEntry("a", "guest", null, null, 0, null, DateTimeOffset.UnixEpoch));
        journal.Add(new JournalEntry("b", "guest", null, null, 0, null, DateTimeOffset.UnixEpoch));

        journal.Replace([journal.Entries[1]]);

        Assert.Equal(["b"], new FileUndoJournal(FilePath).Entries.Select(e => e.StepId));
        Assert.False(File.Exists(FilePath + ".tmp"));
    }
}

public class SharingCompositionTests
{
    [Theory]
    [InlineData("conecta")]
    [InlineData("rodada2")]
    [InlineData("pacote")]
    [InlineData("falha")]
    [InlineData("servidor-modo-conta")]
    [InlineData("cliente-24h2-convidado")]
    [InlineData("erro-lado-servidor")]
    [InlineData("445-fechada")]
    [InlineData("dominio")]
    [InlineData("named-pipe-sem-servidor-preparado")]
    public void Todo_cenario_de_demonstracao_monta(string scenario)
    {
        var parts = SharingComposition.CreateDemo(scenario);

        Assert.NotNull(parts);
        Assert.IsType<InMemorySharingSystem>(parts.System);       // nada toca o computador de verdade
        Assert.IsType<InMemoryUndoJournal>(parts.Journal);        // nem o disco
    }

    [Fact]
    public void Cenario_que_nao_existe_devolve_nulo() => Assert.Null(SharingComposition.CreateDemo("nao-existe"));
}
