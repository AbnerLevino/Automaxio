using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing.Sharing;

namespace AutomationPlatform.Tests;

public class SharingStepRunnerTests
{
    private const string PrintKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Print";
    private static readonly KnowledgeTable Table = KnowledgeTable.Default;

    private static (SharingStepRunner Runner, InMemorySharingSystem System, InMemoryUndoJournal Journal) Build(
        string? server = null, Func<CancellationToken, Task<SharingCredential?>>? credentials = null)
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        return (new SharingStepRunner(system, journal, Table, null, server, credentials), system, journal);
    }

    [Fact]
    public async Task Passo_de_registro_grava_confere_e_guarda_o_valor_de_antes()
    {
        var (runner, system, journal) = Build();
        system.SetDword(PrintKey, "RpcAuthnLevelPrivacyEnabled", 1);

        var result = await runner.ApplyAsync("printing.share.rpc-privacy-off", default);

        Assert.True(result.Applied);
        Assert.Equal(0, system.GetDword(PrintKey, "RpcAuthnLevelPrivacyEnabled"));
        var entry = Assert.Single(journal.Entries);
        Assert.Equal(("dword", 1), (entry.Kind, entry.Previous));
    }

    [Fact]
    public async Task Valor_que_nao_existia_fica_registrado_como_nulo_para_ser_apagado_depois()
    {
        var (runner, system, journal) = Build();

        await runner.ApplyAsync("printing.share.rpc-privacy-off", default);

        Assert.Null(Assert.Single(journal.Entries).Previous);
        Assert.Equal(0, system.GetDword(PrintKey, "RpcAuthnLevelPrivacyEnabled"));
    }

    [Fact]
    public async Task Valor_que_ja_esta_certo_nao_mexe_nem_entra_no_diario()
    {
        var (runner, system, journal) = Build();
        system.SetDword(PrintKey, "RpcAuthnLevelPrivacyEnabled", 0);

        var result = await runner.ApplyAsync("printing.share.rpc-privacy-off", default);

        Assert.True(result.Applied);
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public async Task Windows_que_nega_a_gravacao_nao_e_dado_como_aplicado()
    {
        var (runner, system, _) = Build();
        system.DenyWrites = true;

        var result = await runner.ApplyAsync("printing.share.rpc-privacy-off", default);

        Assert.False(result.Applied);
        Assert.Contains("não permitiu", result.Detail);
    }

    [Fact]
    public async Task Convidado_ativado_e_conferido_e_guardado_para_desativar_depois()
    {
        var (runner, system, journal) = Build();

        var result = await runner.ApplyAsync("printing.share.guest-account-on", default);

        Assert.True(result.Applied);
        Assert.True(system.IsGuestEnabled());
        Assert.Equal(("guest", 0), (journal.Entries[0].Kind, journal.Entries[0].Previous));
    }

    [Fact]
    public async Task Sem_conta_convidado_no_computador_o_passo_nao_se_aplica()
    {
        var (runner, system, _) = Build();
        system.RemoveGuestAccount();

        Assert.False((await runner.ApplyAsync("printing.share.guest-account-on", default)).Applied);
    }

    [Fact]
    public async Task Conta_de_compartilhamento_e_comum_com_senha_forte_mostrada_so_no_resultado()
    {
        var (runner, system, journal) = Build();

        var result = await runner.ApplyAsync("printing.share.support-account", default);

        Assert.True(result.Applied);
        Assert.True(system.UserExists(SharingStepRunner.SupportAccountName));
        Assert.NotNull(result.Secret);
        Assert.Equal(16, result.Secret!.Length);
        Assert.DoesNotContain(result.Secret, result.Detail);                                  // a senha não vai no texto que o relatório guarda
        Assert.DoesNotContain(journal.Entries, e => e.ToString()!.Contains(result.Secret));   // nem no diário
    }

    [Fact]
    public async Task Conta_que_ja_existe_ganha_senha_nova_e_nao_vira_conta_criada_no_historico()
    {
        var (runner, system, journal) = Build();
        system.CreateUser(SharingStepRunner.SupportAccountName, "x");

        var result = await runner.ApplyAsync("printing.share.support-account", default);

        Assert.True(result.Applied);
        Assert.NotNull(result.Secret);
        Assert.Equal(1, system.PasswordResets);
        Assert.Empty(journal.Entries);   // desfazer não pode apagar uma conta que já existia
    }

    [Fact]
    public async Task Limpar_conexoes_so_conta_como_mudanca_quando_fechou_alguma()
    {
        var (runner, system, journal) = Build("SERVIDOR");
        system.OpenConnections = 2;

        Assert.True((await runner.ApplyAsync("printing.share.clear-connections", default)).Changed);
        Assert.False((await runner.ApplyAsync("printing.share.clear-connections", default)).Changed);
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public async Task O_terminal_mostra_o_comando_e_o_antes_e_depois_conferidos()
    {
        var (runner, _, _) = Build();

        var result = await runner.ApplyAsync("printing.share.rpc-privacy-off", default);

        Assert.Equal("> reg add x\nantes: (não existia)   depois: 0   conferido", result.Transcript("reg add x"));
    }

    [Fact]
    public async Task Passo_que_ja_estava_feito_diz_que_nada_mudou()
    {
        var (runner, _, _) = Build();
        await runner.ApplyAsync("printing.share.password-protection-on", default);

        var again = await runner.ApplyAsync("printing.share.password-protection-on", default);

        Assert.True(again.Applied);
        Assert.False(again.Changed);
    }

    [Fact]
    public async Task Credencial_e_guardada_para_o_servidor_digitado_e_a_senha_nao_vai_ao_diario()
    {
        var (runner, system, journal) = Build("SERVIDOR", _ => Task.FromResult<SharingCredential?>(new SharingCredential("automaxion-print", "Segredo#123")));

        var result = await runner.ApplyAsync("printing.share.credential-save", default);

        Assert.True(result.Applied);
        Assert.Equal((@"SERVIDOR\automaxion-print", "Segredo#123"), system.Credentials["SERVIDOR"]);
        Assert.DoesNotContain(journal.Entries, e => e.ToString()!.Contains("Segredo"));
        Assert.DoesNotContain("Segredo", result.Detail);
    }

    [Fact]
    public async Task Pessoa_que_nao_informa_a_conta_deixa_o_passo_sem_aplicar()
    {
        var (runner, system, _) = Build("SERVIDOR", _ => Task.FromResult<SharingCredential?>(null));

        Assert.False((await runner.ApplyAsync("printing.share.credential-save", default)).Applied);
        Assert.Empty(system.Credentials);
    }

    [Theory]
    [InlineData("printing.share.network-private")]   // documentado, mas a automação ainda não executa
    [InlineData("printing.share.nao-existe")]
    public async Task Passo_nao_executado_ou_desconhecido_nunca_e_aplicado(string id)
    {
        var (runner, _, journal) = Build();

        Assert.False((await runner.ApplyAsync(id, default)).Applied);
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public async Task Reiniciar_o_servico_depende_do_windows_conseguir()
    {
        var (runner, system, _) = Build();
        Assert.True((await runner.ApplyAsync("printing.spooler.restart", default)).Applied);

        system.SpoolerRestartWorks = false;
        Assert.False((await runner.ApplyAsync("printing.spooler.restart", default)).Applied);
    }

    [Fact]
    public void A_senha_gerada_tem_as_quatro_classes_e_nunca_se_repete()
    {
        var passwords = Enumerable.Range(0, 50).Select(_ => PasswordGenerator.Create()).ToList();

        Assert.Equal(50, passwords.Distinct().Count());
        Assert.All(passwords, p =>
        {
            Assert.Equal(16, p.Length);
            Assert.Contains(p, char.IsUpper);
            Assert.Contains(p, char.IsLower);
            Assert.Contains(p, char.IsDigit);
            Assert.Contains(p, c => !char.IsLetterOrDigit(c));
        });
    }
}

public class SharingRestorerTests
{
    private const string PrintKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Print";

    [Fact]
    public async Task Restaurar_desfaz_tudo_e_esvazia_o_diario()
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        var runner = new SharingStepRunner(system, journal, KnowledgeTable.Default, null, "SERVIDOR",
            _ => Task.FromResult<SharingCredential?>(new SharingCredential("u", "p")));
        system.SetDword(PrintKey, "RpcAuthnLevelPrivacyEnabled", 1);
        foreach (var id in new[] { "printing.share.rpc-privacy-off", "printing.share.guest-account-on", "printing.share.support-account", "printing.share.credential-save" })
            await runner.ApplyAsync(id, default);

        var result = await SharingRestorer.RestoreAsync(journal, system, KnowledgeTable.Default, default);

        Assert.Equal(4, result.Restored);
        Assert.Empty(result.Failures);
        Assert.DoesNotContain(journal.Entries, e => e.IsActive);
        Assert.Equal(1, system.GetDword(PrintKey, "RpcAuthnLevelPrivacyEnabled"));   // voltou ao valor de antes
        Assert.False(system.IsGuestEnabled());
        Assert.False(system.UserExists(SharingStepRunner.SupportAccountName));
        Assert.Empty(system.Credentials);
        Assert.True(system.SpoolerRestarts > 0);
    }

    [Fact]
    public async Task Valor_que_nao_existia_e_apagado_na_restauracao()
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        await new SharingStepRunner(system, journal, KnowledgeTable.Default).ApplyAsync("printing.share.point-and-print-off", default);

        await SharingRestorer.RestoreAsync(journal, system, KnowledgeTable.Default, default);

        Assert.Null(system.GetDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\PointAndPrint", "RestrictDriverInstallationToAdministrators"));
    }

    [Fact]
    public async Task O_que_nao_deu_para_desfazer_continua_no_diario_e_e_avisado()
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        await new SharingStepRunner(system, journal, KnowledgeTable.Default).ApplyAsync("printing.share.rpc-privacy-off", default);
        system.DenyWrites = true;

        var result = await SharingRestorer.RestoreAsync(journal, system, KnowledgeTable.Default, default);

        Assert.Equal(0, result.Restored);
        Assert.Single(result.Failures);
        Assert.Single(journal.Entries);
    }
}

public class SharingAddressTests
{
    [Theory]
    [InlineData("SERVIDOR", "SERVIDOR", null, false)]
    [InlineData(@"\\SERVIDOR", "SERVIDOR", null, false)]
    [InlineData("192.168.0.234", "192.168.0.234", null, true)]
    [InlineData(@"\\192.168.0.234\Elgin i7", "192.168.0.234", "Elgin i7", true)]
    [InlineData("  caixa-01.loja.local ", "caixa-01.loja.local", null, false)]
    [InlineData(@"\\SERVIDOR\", "SERVIDOR", null, false)]
    public void Endereco_valido_e_entendido(string text, string server, string? share, bool isIp)
    {
        var target = SharingAddress.Parse(text);

        Assert.NotNull(target);
        Assert.Equal((server, share, isIp), (target.Server, target.Share, target.IsIp));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("servidor; rm -rf")]
    [InlineData("serv idor")]
    [InlineData("srv\"x")]
    [InlineData("-servidor")]
    [InlineData("192.168.0.999")]
    [InlineData(@"\\SERVIDOR\imp&ressora")]
    [InlineData("servidor|calc")]
    public void Endereco_que_poderia_virar_comando_ou_caminho_estranho_e_recusado(string? text) =>
        Assert.Null(SharingAddress.Parse(text));

    [Theory]
    [InlineData("Elgin i7 (USB)", "Elgin-i7-USB")]
    [InlineData("HP LaserJet 1020", "HP-LaserJet-1020")]
    [InlineData("###", "Impressora")]
    public void Nome_do_compartilhamento_sugerido_e_curto_e_seguro(string printer, string expected) =>
        Assert.Equal(expected, SharingAddress.SuggestShareName(printer));

    [Fact]
    public void Nome_muito_longo_e_cortado_em_31_caracteres() =>
        Assert.True(SharingAddress.SuggestShareName(new string('a', 80)).Length <= 31);
}
