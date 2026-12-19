using AutomationPlatform.Diagnostics.Printing.Sharing;

namespace AutomationPlatform.Tests;

public class SharingClassifierTests
{
    private static readonly KnowledgeTable Table = KnowledgeTable.Default;
    private static readonly WindowsInfo Pro24H2 = new(26100, "Professional");

    private static ConnectContext Context(
        ServerMode mode, WindowsInfo? client = null, bool portOpen = true, params string[] serverApplied) =>
        new(mode, true, portOpen, client ?? Pro24H2, null, serverApplied.ToHashSet());

    private static Classification Classify(int error, ConnectContext context, int seen = 0) =>
        ErrorClassifier.Classify(Table, error, context, seen);

    [Theory]
    [InlineData(0x11B)]
    [InlineData(0x43)]
    [InlineData(0x6BA)]
    public void Erros_do_servidor_nunca_viram_passo_no_cliente(int error) =>
        Assert.Equal(ErrorSide.Server, Classify(error, Context(ServerMode.NoPassword), seen: 3).Side);

    [Fact]
    public void Acesso_negado_sem_senha_vai_ao_servidor_e_so_na_volta_ao_cliente()
    {
        Assert.Equal(ErrorSide.Server, Classify(0x5, Context(ServerMode.NoPassword)).Side);
        Assert.Equal(["K4"], Classify(0x5, Context(ServerMode.NoPassword), seen: 1).Groups);
        Assert.Equal(ErrorSide.Server, Classify(0x5, Context(ServerMode.Account), seen: 1).Side);
    }

    [Fact]
    public void Senha_errada_depende_do_modo()
    {
        Assert.Equal(ErrorSide.Server, Classify(0x52E, Context(ServerMode.NoPassword)).Side);
        Assert.Equal(["K1", "K2"], Classify(0x52E, Context(ServerMode.Account)).Groups);
        Assert.Equal(ErrorSide.Server, Classify(0x52E, Context(ServerMode.Unknown)).Side);
    }

    [Fact]
    public void Caminho_nao_encontrado_so_e_do_cliente_quando_e_o_convidado_disfarcado()
    {
        Assert.Equal(["K4"], Classify(0x35, Context(ServerMode.NoPassword)).Groups);
        Assert.Equal(ErrorSide.Server, Classify(0x35, Context(ServerMode.NoPassword, portOpen: false)).Side);
        Assert.Equal(ErrorSide.Server, Classify(0x35, Context(ServerMode.NoPassword, new WindowsInfo(26100, "Core"))).Side);
        Assert.Equal(ErrorSide.Server, Classify(0x35, Context(ServerMode.Account)).Side);
    }

    [Fact]
    public void Pipes_nomeados_so_quando_o_servidor_foi_preparado()
    {
        Assert.Equal(ErrorSide.Server, Classify(0x709, Context(ServerMode.NoPassword)).Side);
        var prepared = Context(ServerMode.NoPassword, serverApplied: ["printing.share.rpc-protocols", "printing.share.rpc-privacy-off"]);
        Assert.Equal(["K3"], Classify(0x709, prepared).Groups);
    }

    [Fact]
    public void Erro_desconhecido_fica_sem_lado() =>
        Assert.Equal(ErrorSide.Unknown, Classify(0x12345, Context(ServerMode.NoPassword)).Side);

    [Fact]
    public void No_Home_o_grupo_do_convidado_nao_mexe_na_assinatura()
    {
        var k4 = Table.Groups.Single(g => g.Id == "K4");

        Assert.Equal(["printing.share.insecure-guest-on"],
            ErrorClassifier.ClientSteps(Table, k4, Context(ServerMode.NoPassword, new WindowsInfo(26100, "Core"))));
        Assert.Equal(2, ErrorClassifier.ClientSteps(Table, k4, Context(ServerMode.NoPassword)).Count);
    }

    [Theory]
    [InlineData(26100, "Professional", true, true)]
    [InlineData(26100, "Core", false, false)]
    [InlineData(26100, "ServerStandard", true, false)]
    [InlineData(19045, "Enterprise", false, false)]
    public void Assinatura_exigida_por_edicao_e_build(int build, string edition, bool outbound, bool inbound)
    {
        var info = new WindowsInfo(build, edition);

        Assert.Equal(outbound, info.RequiresOutboundSigning);
        Assert.Equal(inbound, info.RequiresInboundSigning);
    }
}

public class SharingGroupRunnerTests
{
    private static async Task<(GroupResult Result, InMemorySharingSystem System)> Apply(InMemorySharingSystem system, params string[] steps)
    {
        var runner = new SharingStepRunner(system, new InMemoryUndoJournal(), KnowledgeTable.Default);
        return (await GroupRunner.ApplyAsync(runner, KnowledgeTable.Default, steps, default), system);
    }

    [Fact]
    public async Task Dois_passos_de_spooler_reiniciam_uma_vez_so()
    {
        var (result, system) = await Apply(new InMemorySharingSystem(), "printing.share.rpc-protocols", "printing.share.rpc-privacy-off");

        Assert.Equal(1, system.SpoolerRestarts);
        Assert.Equal(GroupRunner.SpoolerRestart, result.Applied[^1]);
        Assert.True(result.Restarted);
    }

    [Fact]
    public async Task Nada_mudou_nada_reinicia()
    {
        var (_, system) = await Apply(new InMemorySharingSystem(), "printing.share.rpc-protocols");
        var (again, _) = await Apply(system, "printing.share.rpc-protocols");

        Assert.Equal(1, system.SpoolerRestarts);
        Assert.False(again.Restarted);
    }

    [Fact]
    public async Task Protecao_por_senha_reinicia_o_servico_servidor()
    {
        var (_, system) = await Apply(new InMemorySharingSystem(), "printing.share.password-protection-off");

        Assert.Equal(1, system.ServerServiceRestarts);
        Assert.Equal(0, system.SpoolerRestarts);
    }
}

public class SharingConnectionCodeTests
{
    private static readonly KnowledgeTable Table = KnowledgeTable.Default;

    private static ConnectionCode Sample() => new(
        "SERVIDOR", ["192.168.0.10"], "Balcão-1", ServerMode.Account, 26100, "Professional",
        ["printing.share.rpc-protocols"], DateTimeOffset.UnixEpoch);

    [Fact]
    public void Codigo_vai_e_volta()
    {
        var back = ConnectionCode.TryDecode("  " + Sample().Encode() + "\n", Table);

        Assert.NotNull(back);
        Assert.Equal(("SERVIDOR", "Balcão-1", ServerMode.Account, 26100), (back.Computer, back.Share, back.Mode, back.Build));
        Assert.Equal(["192.168.0.10"], back.Addresses);
    }

    [Theory]
    [InlineData("AMX2:abc")]
    [InlineData("AMX1:nao-e-base64!")]
    [InlineData("AMX1:e30=")]
    [InlineData("SERVIDOR")]
    public void Texto_que_nao_e_codigo_desta_versao_e_recusado(string text) => Assert.Null(ConnectionCode.TryDecode(text, Table));

    [Fact]
    public void Campo_adulterado_e_recusado()
    {
        Assert.Null(ConnectionCode.TryDecode((Sample() with { Computer = @"a\b" }).Encode(), Table));
        Assert.Null(ConnectionCode.TryDecode((Sample() with { Addresses = ["exemplo.com"] }).Encode(), Table));
        Assert.Null(ConnectionCode.TryDecode((Sample() with { Share = "a/b" }).Encode(), Table));
        Assert.Null(ConnectionCode.TryDecode((Sample() with { Applied = ["format.c"] }).Encode(), Table));
    }
}
