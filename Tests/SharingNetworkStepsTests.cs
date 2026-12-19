using AutomationPlatform.Diagnostics.Printing.Sharing;

namespace AutomationPlatform.Tests;

/// <summary>Os passos que fazem o que a tela "Configurações de compartilhamento avançadas" faz: rede, compartilhamento e proteção por senha.</summary>
public class SharingNetworkStepsTests
{
    private const string Discovery = SharingStepRunner.NetworkDiscoveryGroup;
    private const string FileAndPrinter = SharingStepRunner.FileAndPrinterSharingGroup;
    private const string LsaKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Lsa";

    private static (SharingStepRunner Runner, InMemorySharingSystem System, InMemoryUndoJournal Journal) Build()
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        return (new SharingStepRunner(system, journal, KnowledgeTable.Default), system, journal);
    }

    [Fact]
    public async Task Descoberta_de_rede_liga_o_grupo_em_todos_os_tipos_de_rede_e_deixa_os_servicos_automaticos_e_ligados()
    {
        var (runner, system, journal) = Build();

        var result = await runner.ApplyAsync("printing.share.network-discovery-all", default);

        Assert.True(result.Applied);
        Assert.Equal(SharingStepRunner.AllProfiles, system.GetFirewallGroupProfiles(Discovery));
        Assert.All(new[] { "FDResPub", "SSDPSRV", "upnphost", "fdPHost" }, s =>
        {
            Assert.Equal(2, system.GetServiceStartMode(s));
            Assert.Contains(s, system.StartedServices);
        });
        // O diário guarda o antes: o grupo e cada serviço que estava manual (3) ou desativado (4).
        Assert.Contains(journal.Entries, e => e is { Kind: "firewall", Name: Discovery, Previous: 0 });
        Assert.Contains(journal.Entries, e => e is { Kind: "service", Name: "SSDPSRV", Previous: 4 });
    }

    [Fact]
    public async Task Compartilhamento_de_arquivos_e_impressoras_liga_o_outro_grupo_e_o_servico_servidor()
    {
        var (runner, system, _) = Build();

        var result = await runner.ApplyAsync("printing.share.file-printer-sharing-all", default);

        Assert.True(result.Applied);
        Assert.Equal(SharingStepRunner.AllProfiles, system.GetFirewallGroupProfiles(FileAndPrinter));
        Assert.Contains("LanmanServer", system.StartedServices);
        Assert.Equal(0, system.GetFirewallGroupProfiles(Discovery));   // não mexeu no outro grupo
    }

    [Fact]
    public async Task Grupo_ja_ligado_em_todas_as_redes_nao_entra_no_diario()
    {
        var (runner, system, journal) = Build();
        system.SetFirewallGroupProfiles(FileAndPrinter, SharingStepRunner.AllProfiles);

        var result = await runner.ApplyAsync("printing.share.file-printer-sharing-all", default);

        Assert.True(result.Applied);
        Assert.Contains("já estava", result.Detail);
        Assert.DoesNotContain(journal.Entries, e => e.Kind == "firewall");
    }

    [Fact]
    public async Task Windows_que_nega_a_mudanca_do_firewall_nao_e_dado_como_aplicado()
    {
        var (runner, system, _) = Build();
        system.DenyWrites = true;

        var result = await runner.ApplyAsync("printing.share.network-discovery-all", default);

        Assert.False(result.Applied);
        Assert.Contains("não permitiu", result.Detail);
    }

    [Fact]
    public async Task Protecao_por_senha_desligada_grava_forceguest_e_guarda_o_valor_de_antes()
    {
        var (runner, system, journal) = Build();
        system.SetDword(LsaKey, "forceguest", 0);

        var result = await runner.ApplyAsync("printing.share.password-protection-off", default);

        Assert.True(result.Applied);
        Assert.Equal(1, system.GetDword(LsaKey, "forceguest"));
        Assert.Equal(0, Assert.Single(journal.Entries).Previous);
    }

    [Fact]
    public async Task Restaurar_devolve_as_redes_que_estavam_ligadas_e_o_tipo_de_inicializacao_dos_servicos()
    {
        var (runner, system, journal) = Build();
        system.SetFirewallGroupProfiles(Discovery, 2);   // só a rede privada estava ligada
        await runner.ApplyAsync("printing.share.network-discovery-all", default);
        Assert.Equal(SharingStepRunner.AllProfiles, system.GetFirewallGroupProfiles(Discovery));

        var result = await SharingRestorer.RestoreAsync(journal, system, KnowledgeTable.Default, default);

        Assert.Empty(result.Failures);
        Assert.Equal(2, system.GetFirewallGroupProfiles(Discovery));     // voltou a só a privada, não a nenhuma
        Assert.Equal(3, system.GetServiceStartMode("FDResPub"));          // manual como era
        Assert.Equal(4, system.GetServiceStartMode("SSDPSRV"));           // desativado como era
        Assert.DoesNotContain(journal.Entries, e => e.IsActive);
    }

    [Theory]
    [InlineData("firewall", "Grupo qualquer do firewall", 0)]
    [InlineData("firewall", Discovery, 99)]
    [InlineData("service", "WinDefend", 4)]
    [InlineData("service", "SSDPSRV", 9)]
    public async Task Restauracao_ignora_entrada_de_firewall_ou_servico_que_o_catalogo_nao_conhece(string kind, string name, int previous)
    {
        var system = new InMemorySharingSystem();
        var journal = new InMemoryUndoJournal();
        journal.Add(new JournalEntry("printing.share.x", kind, null, name, previous, null, DateTimeOffset.UnixEpoch));

        var result = await SharingRestorer.RestoreAsync(journal, system, KnowledgeTable.Default, default);

        Assert.Equal(0, result.Restored);
        Assert.Contains("desconhecida", Assert.Single(result.Failures));
        Assert.NotNull(Assert.Single(journal.Entries).Refusal);   // a linha suspeita fica registrada como recusada
    }

    [Fact]
    public void O_pacote_do_servidor_so_liga_rede_compartilhamento_e_senha_e_deixa_conta_e_rpc_de_fora()
    {
        var pack = KnowledgeTable.Default.ServerPackage;

        Assert.Equal(
            ["printing.share.guest-account-on", "printing.share.network-discovery-all", "printing.share.file-printer-sharing-all",
             "printing.share.password-protection-off", "printing.spooler.restart"], pack);
        Assert.DoesNotContain("printing.share.support-account", pack);
        Assert.DoesNotContain("printing.share.rpc-privacy-off", pack);
        Assert.Equal(StepRisk.High, KnowledgeTable.Default.Step("printing.share.network-discovery-all").Risk);   // inclui rede pública: risco alto, dito na confirmação
    }
}
