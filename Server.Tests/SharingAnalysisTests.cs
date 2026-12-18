using AutomationPlatform.Contracts;
using AutomationPlatform.Server.Api.Analysis;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Server.Tests;

public class SharingAnalyzerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    private static TimelineEntry Attempt(int n, string phase, int? error, string[] applied, bool connected, int version = 1) =>
        SharingTimeline.ToEntry(T0.AddSeconds(n * 10), new ConnectAttempt(n, phase, error, applied, connected, version));

    private static TimelineEntry Context(string target, string? server = null) => new(T0, TimelineKind.TechnicalNote, "contexto",
        new Dictionary<string, string> { ["type"] = "connect-context", ["target"] = target }
            .Concat(server is null ? [] : [new KeyValuePair<string, string>("server", server)]).ToDictionary());

    private static JourneyInput Connect(int number, params TimelineEntry[] entries) =>
        new(number, AutomationResult.Resolved, Reports.Make(timeline: entries) with { DiagnosticId = SharingAnalyzer.ConnectDiagnosticId });

    private static JourneyInput FirstTry(int n, string? server = "SERVIDOR") =>
        Connect(n, Context(server is null ? "ip" : "name", server), Attempt(1, SharingTimeline.Initial, null, [], true));

    private static JourneyInput OneTargetedRound(int n) =>
        Connect(n, Context("name", "SERVIDOR"),
            Attempt(1, SharingTimeline.Initial, 0x11B, [], false),
            Attempt(2, SharingTimeline.Targeted, null, ["printing.share.rpc-privacy-off", "printing.spooler.restart"], true));

    private static JourneyInput NeverConnects(int n) =>
        Connect(n, Context("name", "OUTRO"),
            Attempt(1, SharingTimeline.Initial, 0x35, [], false),
            Attempt(2, SharingTimeline.Package, 0x35, ["printing.share.insecure-guest-on"], false),
            Attempt(3, SharingTimeline.Package, 0x35, ["printing.share.smb-signing-off"], false));

    [Fact]
    public void Conta_como_cada_atendimento_conectou()
    {
        var overview = SharingAnalyzer.Analyze([FirstTry(1), OneTargetedRound(2), NeverConnects(3)]);

        Assert.Equal((3, 3, 2), (overview.Total, overview.Sessions, overview.Connected));
        Assert.Equal(1, overview.ConnectedFirstTry);
        Assert.Equal(1, overview.NeededTargeted);
        Assert.Equal(1, overview.NeededPackage);
    }

    [Fact]
    public void Pares_erro_passo_dizem_se_a_conexao_veio_depois_do_passo()
    {
        var overview = SharingAnalyzer.Analyze([OneTargetedRound(1), OneTargetedRound(2), NeverConnects(3)]);

        var rpc = overview.Pairs.Single(p => p is { Error: "0x0000011B", StepId: "printing.share.rpc-privacy-off" });
        Assert.Equal((2, 2), (rpc.Tried, rpc.Connected));
        var guest = overview.Pairs.Single(p => p is { Error: "0x00000035", StepId: "printing.share.insecure-guest-on" });
        Assert.Equal((1, 0), (guest.Tried, guest.Connected));
    }

    [Fact]
    public void Compara_versoes_da_tabela()
    {
        var v1 = FirstTry(1);
        var v2 = Connect(2, Attempt(1, SharingTimeline.Initial, null, [], true, version: 2));
        var v2Fail = Connect(3, Attempt(1, SharingTimeline.Initial, 0x35, [], false, version: 2));

        var overview = SharingAnalyzer.Analyze([v1, v2, v2Fail]);

        Assert.Equal([new SharingVersionStat(1, 1, 1), new SharingVersionStat(2, 2, 1)], overview.Versions);
    }

    [Fact]
    public void Servidores_so_aparecem_pelo_nome_nunca_pelo_ip()
    {
        var overview = SharingAnalyzer.Analyze([FirstTry(1, "SERVIDOR"), OneTargetedRound(2), FirstTry(3, server: null), NeverConnects(4)]);

        Assert.Equal([new SharingServerStat("SERVIDOR", 2, 2), new SharingServerStat("OUTRO", 1, 0)], overview.Servers);   // o atendimento por IP não entra
    }

    [Fact]
    public void Atendimento_sem_tentativa_conta_no_total_mas_nao_nas_sessoes()
    {
        var cancelled = Connect(2, Context("name", "SERVIDOR"));

        var overview = SharingAnalyzer.Analyze([FirstTry(1), cancelled]);

        Assert.Equal((2, 1), (overview.Total, overview.Sessions));
    }

    [Fact]
    public void Atendimentos_de_outros_diagnosticos_sao_ignorados()
    {
        var other = new JourneyInput(9, AutomationResult.Resolved, Reports.Make());

        var overview = SharingAnalyzer.Analyze([other, FirstTry(1)]);

        Assert.Equal(1, overview.Total);
    }

    [Fact]
    public void Sem_nenhum_atendimento_tudo_e_zero_e_as_listas_vazias()
    {
        var overview = SharingAnalyzer.Analyze([]);

        Assert.Equal((0, 0, 0), (overview.Total, overview.Sessions, overview.Connected));
        Assert.Empty(overview.Pairs);
        Assert.Empty(overview.Versions);
        Assert.Empty(overview.Servers);
    }

    [Fact]
    public void Entrada_mal_formada_nao_derruba_a_analise()
    {
        var broken = Connect(1, new TimelineEntry(T0, TimelineKind.TechnicalNote, "x",
            new Dictionary<string, string> { ["type"] = SharingTimeline.AttemptType, ["attempt"] = "abc" }));

        var overview = SharingAnalyzer.Analyze([broken, FirstTry(2)]);

        Assert.Equal((2, 1), (overview.Total, overview.Sessions));
    }
}

public class SharingApiTests
{
    [Fact]
    public async Task Rota_de_compartilhamento_le_as_tentativas_dos_relatorios_enviados()
    {
        using var painel = new PainelFactory();
        var t = new DateTimeOffset(2026, 11, 23, 14, 0, 0, TimeSpan.Zero);
        var entries = new[]
        {
            SharingTimeline.ToEntry(t, new ConnectAttempt(1, SharingTimeline.Initial, 0x11B, [], false, 1)),
            SharingTimeline.ToEntry(t.AddSeconds(5), new ConnectAttempt(2, SharingTimeline.Targeted, null, ["printing.share.rpc-privacy-off"], true, 1))
        };
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, machine: "A", timeline: entries) with { DiagnosticId = SharingAnalyzer.ConnectDiagnosticId });
        await painel.SendOkAsync(Reports.Make(FlowResult.Resolved, machine: "B"));   // outro tipo de atendimento: fora

        var overview = await painel.GetAsync<SharingOverview>("/api/analise/compartilhamento");

        Assert.Equal((1, 1, 1), (overview.Total, overview.Sessions, overview.Connected));
        var pair = Assert.Single(overview.Pairs, p => p.StepId == "printing.share.rpc-privacy-off");
        Assert.Equal(("0x0000011B", 1, 1), (pair.Error, pair.Tried, pair.Connected));
    }
}
