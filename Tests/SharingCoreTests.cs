using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing.Sharing;

namespace AutomationPlatform.Tests;

public class SharingTimelineTests
{
    [Theory]
    [InlineData(0x11B, "0x0000011B")]
    [InlineData(5, "0x00000005")]
    [InlineData(unchecked((int)0x80070035), "0x80070035")]
    public void Codigo_e_mostrado_como_o_windows_mostra(int code, string text) =>
        Assert.Equal(text, SharingTimeline.FormatError(code));

    [Theory]
    [InlineData("0x11B", 0x11B)]
    [InlineData("0x0000011b", 0x11B)]
    [InlineData("  0X5 ", 5)]
    [InlineData("80070035", unchecked((int)0x80070035))]
    public void Codigo_e_lido_em_hexadecimal(string text, int code) => Assert.Equal(code, SharingTimeline.ParseError(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0xZZ")]
    [InlineData("erro")]
    public void Texto_que_nao_e_codigo_vira_nulo(string? text) => Assert.Null(SharingTimeline.ParseError(text));

    [Fact]
    public void Tentativa_vai_e_volta_da_linha_do_tempo_sem_perder_nada()
    {
        var attempt = new ConnectAttempt(3, SharingTimeline.Package, 0xBCB, ["printing.share.rpc-privacy-off", "printing.spooler.restart"], false, 7);

        var entry = SharingTimeline.ToEntry(DateTimeOffset.UnixEpoch, attempt);
        var back = SharingTimeline.TryParse(entry);

        Assert.Equal(TimelineKind.TechnicalNote, entry.Kind);
        Assert.Contains("Tentativa 3 (pacote completo): erro 0x00000BCB", entry.Text);
        Assert.NotNull(back);
        Assert.Equal(attempt.Number, back.Number);
        Assert.Equal(attempt.Phase, back.Phase);
        Assert.Equal(attempt.ErrorCode, back.ErrorCode);
        Assert.Equal(attempt.Applied, back.Applied);
        Assert.Equal(attempt.TableVersion, back.TableVersion);
        Assert.False(back.Connected);
    }

    [Fact]
    public void Conexao_bem_sucedida_nao_traz_codigo_de_erro()
    {
        var entry = SharingTimeline.ToEntry(DateTimeOffset.UnixEpoch, new ConnectAttempt(1, SharingTimeline.Initial, null, [], true, 1));

        Assert.False(entry.Data!.ContainsKey("error"));
        Assert.True(SharingTimeline.TryParse(entry)!.Connected);
    }

    [Fact]
    public void Entrada_de_outro_assunto_ou_mal_formada_nao_e_tentativa()
    {
        Assert.Null(SharingTimeline.TryParse(new TimelineEntry(DateTimeOffset.UnixEpoch, TimelineKind.Narration, "oi")));
        Assert.Null(SharingTimeline.TryParse(new TimelineEntry(DateTimeOffset.UnixEpoch, TimelineKind.TechnicalNote, "x")));
        Assert.Null(SharingTimeline.TryParse(new TimelineEntry(DateTimeOffset.UnixEpoch, TimelineKind.TechnicalNote, "x",
            new Dictionary<string, string> { ["type"] = SharingTimeline.AttemptType, ["attempt"] = "abc" })));
    }
}

public class KnowledgeTableTests
{
    [Fact]
    public void O_catalogo_embutido_carrega_e_passa_na_validacao()
    {
        var table = KnowledgeTable.Default;

        Assert.True(table.Version >= 1);
        Assert.NotEmpty(table.Steps);
        Assert.NotEmpty(table.Groups);
        Assert.NotEmpty(table.Errors);
    }

    [Fact]
    public void Todo_passo_tem_explicacao_comando_e_risco_para_o_ver_mais()
    {
        foreach (var step in KnowledgeTable.Default.Steps.Values)
        {
            Assert.False(string.IsNullOrWhiteSpace(step.Name), step.Id);
            Assert.False(string.IsNullOrWhiteSpace(step.Command), step.Id);
            Assert.False(string.IsNullOrWhiteSpace(step.Note.What), step.Id);
            Assert.False(string.IsNullOrWhiteSpace(step.Note.Why), step.Id);
            Assert.False(string.IsNullOrWhiteSpace(step.Note.Lowers), step.Id);
            Assert.False(string.IsNullOrWhiteSpace(step.Note.Undo), step.Id);
        }
    }

    [Fact]
    public void Os_grupos_so_tem_passos_que_a_automacao_executa() =>
        Assert.All(KnowledgeTable.Default.Groups.SelectMany(g => g.Steps), id => Assert.True(KnowledgeTable.Default.Step(id).Implemented, id));

    [Fact]
    public void O_passo_que_mais_reduz_a_protecao_esta_marcado_como_alto()
    {
        var table = KnowledgeTable.Default;

        Assert.Equal(StepRisk.High, table.Step("printing.share.point-and-print-off").Risk);
        Assert.Equal(StepRisk.High, table.Step("printing.share.insecure-guest-on").Risk);
        Assert.Equal(StepRisk.Low, table.Step("printing.spooler.restart").Risk);
    }

    [Fact]
    public void Erros_conhecidos_listam_correcoes_que_existem_no_catalogo()
    {
        var table = KnowledgeTable.Default;

        foreach (var error in table.Errors)
            Assert.All(error.Fixes, fix => Assert.True(table.Steps.ContainsKey(fix), $"{SharingTimeline.FormatError(error.Code)} -> {fix}"));
        Assert.NotNull(table.FindError(0x11B));
    }

    private const string Minimal = """
        { "version": 1,
          "steps": { "a": { "name": "A", "side": "client", "risk": "Low", "command": "c", "what": "w", "why": "y", "lowers": "l", "undo": "u", "mode": "both", "effect": "immediate", "safeDirection": "none", "confidence": "seed", "implemented": true } },
          "groups": [ { "id": "K1", "side": "client", "mode": "both", "steps": ["a"] } ] }
        """;

    [Fact]
    public void Json_minimo_valido_carrega() => Assert.Equal(1, KnowledgeTable.Parse(Minimal).Version);

    [Fact]
    public void Passo_que_nenhuma_regra_usa_e_permitido_no_catalogo()
    {
        const string extra = "\"b\": { \"name\": \"B\", \"side\": \"client\", \"risk\": \"Low\", \"command\": \"c\", \"what\": \"w\", \"why\": \"y\", \"lowers\": \"l\", \"undo\": \"u\", \"mode\": \"both\", \"effect\": \"immediate\", \"safeDirection\": \"none\", \"confidence\": \"seed\", \"implemented\": false }, ";

        var table = KnowledgeTable.Parse(Minimal.Replace("\"steps\": { \"a\"", "\"steps\": { " + extra + "\"a\""));

        Assert.Equal(2, table.Steps.Count);
    }

    [Fact]
    public void Grupo_com_passo_inexistente_falha_ao_carregar() =>
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Minimal.Replace("\"steps\": [\"a\"]", "\"steps\": [\"x\"]")));

    [Fact]
    public void Grupo_repetido_no_mesmo_modo_falha()
    {
        const string group = "{ \"id\": \"K1\", \"side\": \"client\", \"mode\": \"both\", \"steps\": [\"a\"] }";

        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Minimal.Replace(group, group + ", " + group)));
    }

    [Fact]
    public void Passo_sem_explicacao_falha_ao_carregar() =>
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Minimal.Replace("\"what\": \"w\"", "\"what\": \"\"")));

    [Fact]
    public void Passo_do_lado_errado_no_grupo_falha() =>
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Minimal.Replace("\"side\": \"client\", \"mode\": \"both\", \"steps\"", "\"side\": \"server\", \"mode\": \"both\", \"steps\"")));

    [Fact]
    public void Passo_ainda_nao_executado_nao_pode_estar_num_grupo() =>
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Minimal.Replace("\"implemented\": true", "\"implemented\": false")));

    [Fact]
    public void Json_quebrado_ou_sem_versao_falha()
    {
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse("{ nao e json"));
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Minimal.Replace("\"version\": 1", "\"version\": 0")));
    }
}

public class KnowledgeTableV3Tests
{
    [Fact]
    public void Todo_passo_e_todo_erro_do_catalogo_tem_frase_curta_de_uma_linha()
    {
        var table = KnowledgeTable.Default;

        Assert.All(table.Steps.Values, step => Assert.InRange(step.Short?.Length ?? 0, 1, KnowledgeTable.MaxShortLength));
        Assert.All(table.Errors, error => Assert.InRange(error.Short?.Length ?? 0, 1, KnowledgeTable.MaxShortLength));
    }

    [Fact]
    public void Tempo_esgotado_e_impressora_que_nao_pode_ser_compartilhada_sao_do_lado_do_servidor()
    {
        var table = KnowledgeTable.Default;

        Assert.All(new[] { 0x5B4, 0xBCE }, code =>
        {
            var error = table.FindError(code);
            Assert.NotNull(error);
            Assert.Equal("server", error.Side);
            Assert.Empty(error.ClientGroups);
        });
    }

    private static readonly KnowledgeTable Table = KnowledgeTable.Default;

    // Ids da versão 2: nenhum pode sumir (diários e relatórios antigos apontam para eles).
    private static readonly string[] VersionTwoIds =
    [
        "printing.share.enable", "printing.share.guest-account-on", "printing.share.support-account", "printing.share.rpc-privacy-off",
        "printing.share.rpc-protocols", "printing.share.rpc-named-pipe", "printing.share.point-and-print-off",
        "printing.share.insecure-guest-on", "printing.share.smb-signing-off", "printing.share.credential-save", "printing.spooler.restart",
        "printing.share.network-private", "printing.share.use-ip", "printing.share.clear-connections", "printing.share.driver-manual",
        "printing.share.local-token-filter", "printing.share.network-discovery-all", "printing.share.file-printer-sharing-all",
        "printing.share.password-protection-off"
    ];

    private static readonly string Json = ReadEmbedded();

    private static string ReadEmbedded()
    {
        using var stream = typeof(KnowledgeTable).Assembly.GetManifestResourceStream("knowledge.json")!;
        using var reader = new StreamReader(stream);
        // No Windows o git (core.autocrlf) entrega o arquivo com CRLF; os trechos abaixo usam \n.
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <summary>Estraga UM trecho do catálogo real e devolve o JSON (falha o teste se o trecho não existir).</summary>
    private static string Broken(string from, string to)
    {
        var at = Json.IndexOf(from, StringComparison.Ordinal);
        Assert.True(at >= 0, from);
        return Json[..at] + to + Json[(at + from.Length)..];
    }

    [Fact]
    public void Versao_tres_mantem_os_ids_antigos_e_traz_os_dois_novos()
    {
        Assert.Equal(3, Table.Version);
        Assert.All(VersionTwoIds, id => Assert.True(Table.Steps.ContainsKey(id), id));
        Assert.True(Table.Step("printing.share.password-protection-on").Implemented);
        Assert.True(Table.Step("printing.share.server-smb-signing-off").Implemented);
    }

    [Fact]
    public void Lados_do_rpc_seguem_a_documentacao()
    {
        Assert.Equal(["printing.share.rpc-protocols", "printing.share.rpc-privacy-off"], Table.Step("printing.share.rpc-named-pipe").Requires);
        Assert.Equal("server", Table.FindError(0x11B)!.Side);
        Assert.Empty(Table.FindError(0x11B)!.ClientGroups);
    }

    [Fact]
    public void Lado_do_52E_depende_do_modo_do_servidor()
    {
        var error = Table.FindError(0x52E)!;

        Assert.Equal("server", error.SideByMode["no-password"]);
        Assert.Equal("client", error.SideByMode["account"]);
    }

    [Fact]
    public void Grupos_tem_um_G3_por_modo_e_o_cliente_vai_do_menor_para_o_maior_risco()
    {
        Assert.Equal(["no-password", "account"], Table.Groups.Where(g => g.Id == "G3").Select(g => g.Mode));
        Assert.Equal(["K0", "K1", "K2", "K3", "K4"], Table.Groups.Where(g => g.Side == "client").Select(g => g.Id));
        var k4 = Table.Groups.Single(g => g.Id == "K4");
        Assert.Equal("client-requires-signing", k4.When["printing.share.smb-signing-off"]);
        Assert.False(k4.When.ContainsKey("printing.share.insecure-guest-on"));
    }

    [Fact]
    public void Cliente_liga_sempre_a_mesma_rede_que_o_servidor_e_nada_alem_disso()
    {
        var k0 = Table.Groups.Single(g => g.Id == "K0");

        Assert.True(k0.Always);
        Assert.Equal(Table.Groups.Single(g => g.Id == "G2").Steps, k0.Steps);
        Assert.Equal(["K0"], Table.Groups.Where(g => g.Always).Select(g => g.Id));
    }

    [Fact]
    public void Codigo_de_status_com_o_bit_alto_e_reconhecido() =>
        Assert.NotNull(Table.FindError(unchecked((int)0xC000A000)));

    [Theory]
    [InlineData("\"mode\": \"both\"", "\"mode\": \"ambos\"")]
    [InlineData("\"effect\": \"immediate\"", "\"effect\": \"reboot\"")]
    [InlineData("\"safeDirection\": \"off\"", "\"safeDirection\": \"value:x\"")]
    [InlineData("\"confidence\": \"doc\"", "\"confidence\": \"certeza\"")]
    [InlineData("\"side\": \"server\",\n      \"sensor\"", "\"sensor\"")]
    [InlineData("\"windows-error\"", "\"palpite\"")]
    [InlineData("\"client-requires-signing\"", "\"as-vezes\"")]
    [InlineData("\"K4\"\n      ]", "\"G2\"\n      ]")]
    public void Valor_invalido_no_catalogo_falha_ao_carregar(string from, string to) =>
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Broken(from, to)));

    [Fact]
    public void Requires_que_aponta_para_passo_do_cliente_falha() =>
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Broken(
            "\"requires\": [\n        \"printing.share.rpc-protocols\"", "\"requires\": [\n        \"printing.share.credential-save\"")));
}

public class RulesTablePolicyTests
{
    private static readonly KnowledgeTable Table = KnowledgeTable.Default;
    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    private static RulesTablePolicy Policy(ServerMode mode = ServerMode.NoPassword) =>
        new(Table, new ConnectContext(mode, true, true, new WindowsInfo(26100, "Professional"), null, new HashSet<string>()));

    [Fact]
    public void Erro_do_servidor_so_orienta() =>
        Assert.IsType<NextStep.ServerSide>(Policy().Decide(new PolicyState(0x11B, 0, false, None)));

    [Fact]
    public void Bloqueio_de_convidado_manda_o_grupo_dos_dois_passos_juntos()
    {
        var next = Assert.IsType<NextStep.Targeted>(Policy().Decide(new PolicyState(0x4F8, 0, false, None)));

        var group = Assert.Single(next.Groups);
        Assert.Equal(("K4", 2), (group.Id, group.Steps.Count));
    }

    [Fact]
    public void Erro_desconhecido_vai_ao_pacote_sem_os_grupos_que_nao_valem()
    {
        var next = Assert.IsType<NextStep.Package>(Policy().Decide(new PolicyState(0x12345, 0, false, None)));

        Assert.Equal(["K1", "K4"], next.Groups.Select(g => g.Id));   // sem K2 (modo sem senha) e sem K3 (servidor não preparado)
    }

    [Fact]
    public void Passo_ja_tentado_nao_volta()
    {
        var tried = new HashSet<string> { "printing.share.clear-connections" };

        var next = Assert.IsType<NextStep.Package>(Policy().Decide(new PolicyState(0x12345, 0, false, tried)));

        Assert.Equal(["K4"], next.Groups.Select(g => g.Id));
    }

    [Fact]
    public void Erro_40_tenta_de_novo_uma_vez_antes_de_mexer()
    {
        Assert.IsType<NextStep.Retry>(Policy().Decide(new PolicyState(0x40, 0, false, None)));
        Assert.IsType<NextStep.Targeted>(Policy().Decide(new PolicyState(0x40, 0, false, None, SeenBefore: 1)));
    }

    [Fact]
    public void Driver_nao_tem_correcao_automatica_e_orienta_instalar_a_mao() =>
        Assert.Contains("driver", Assert.IsType<NextStep.GiveUp>(Policy().Decide(new PolicyState(0xBCB, 0, false, None))).Reason);

    [Fact]
    public void Acabou_o_pacote_sem_conectar_desiste() =>
        Assert.Contains("continua falhando",
            Assert.IsType<NextStep.GiveUp>(Policy().Decide(new PolicyState(0x12345, 0, true, None))).Reason);
}

public class ConnectionLoopTests
{
    private static readonly KnowledgeTable Table = KnowledgeTable.Default;

    private sealed class ScriptedConnector(params ConnectionResult[] results) : ISharedPrinterConnector
    {
        private readonly Queue<ConnectionResult> _results = new(results);

        public Task<ConnectionResult> TryConnectAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_results.Count > 1 ? _results.Dequeue() : _results.Peek());
        }
    }

    private sealed class RecordingRunner : ISharingStepRunner
    {
        public List<string> Applied { get; } = [];

        public Task<StepResult> ApplyAsync(string stepId, CancellationToken cancellationToken)
        {
            Applied.Add(stepId);
            return Task.FromResult(new StepResult(true, "ok"));
        }
    }

    private sealed class Approval(bool yes = true, bool retry = false) : IStepApproval
    {
        public List<NextStep> Asked { get; } = [];

        public Task<bool> ApproveAsync(NextStep step, CancellationToken cancellationToken)
        {
            Asked.Add(step);
            return Task.FromResult(yes);
        }

        public Task<bool> RetryAfterServerFixAsync(NextStep.ServerSide step, CancellationToken cancellationToken)
        {
            Asked.Add(step);
            return Task.FromResult(retry);
        }
    }

    private static ConnectionLoop Loop(ISharedPrinterConnector connector, ISharingStepRunner runner, IStepApproval approval) =>
        new(connector, runner,
            new RulesTablePolicy(Table, new ConnectContext(ServerMode.NoPassword, true, true, new WindowsInfo(26100, "Professional"), null,
                new HashSet<string> { "printing.share.rpc-protocols", "printing.share.rpc-privacy-off" })),
            approval, Table);

    [Fact]
    public async Task Conectou_de_primeira_nao_aplica_nada_nem_pergunta()
    {
        var runner = new RecordingRunner();
        var approval = new Approval();

        var outcome = await Loop(new ScriptedConnector(ConnectionResult.Ok), runner, approval).RunAsync();

        Assert.Equal(ConnectionStatus.Connected, outcome.Status);
        Assert.Empty(runner.Applied);
        Assert.Empty(approval.Asked);
    }

    [Fact]
    public async Task Grupo_com_passo_de_spooler_reinicia_antes_de_tentar_e_registra_no_mesmo_grupo()
    {
        var runner = new RecordingRunner();

        var outcome = await Loop(new ScriptedConnector(ConnectionResult.Failed(0x709), ConnectionResult.Ok), runner, new Approval()).RunAsync();

        Assert.Equal(["printing.share.rpc-named-pipe", "printing.spooler.restart"], runner.Applied);
        var second = outcome.Attempts[1];
        Assert.Equal(["K3"], second.Groups);
        Assert.True(second.Restarted);
    }

    [Fact]
    public async Task Erro_do_servidor_nao_aplica_nada_e_termina_orientando()
    {
        var runner = new RecordingRunner();

        var outcome = await Loop(new ScriptedConnector(ConnectionResult.Failed(0x43)), runner, new Approval()).RunAsync();

        Assert.Equal(ConnectionStatus.ServerSide, outcome.Status);
        Assert.Empty(runner.Applied);
        Assert.Contains("compartilhada", outcome.Reason);
    }

    [Fact]
    public async Task Depois_de_arrumar_o_servidor_tenta_de_novo()
    {
        var outcome = await Loop(new ScriptedConnector(ConnectionResult.Failed(0x11B), ConnectionResult.Ok), new RecordingRunner(), new Approval(retry: true)).RunAsync();

        Assert.Equal(ConnectionStatus.Connected, outcome.Status);
        Assert.Equal(SharingTimeline.Retry, outcome.Attempts[1].Phase);
    }

    [Fact]
    public async Task Tentar_de_novo_no_servidor_tem_limite()
    {
        var outcome = await Loop(new ScriptedConnector(ConnectionResult.Failed(0x11B)), new RecordingRunner(), new Approval(retry: true)).RunAsync();

        Assert.Equal(ConnectionStatus.ServerSide, outcome.Status);
        Assert.Equal(4, outcome.Attempts.Count);
    }

    [Fact]
    public async Task Pessoa_que_recusa_nada_e_aplicado()
    {
        var runner = new RecordingRunner();

        var outcome = await Loop(new ScriptedConnector(ConnectionResult.Failed(0x4F8)), runner, new Approval(yes: false)).RunAsync();

        Assert.Equal(ConnectionStatus.Declined, outcome.Status);
        Assert.Empty(runner.Applied);
    }

    [Fact]
    public async Task Cancelar_interrompe_o_ciclo()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Loop(new ScriptedConnector(ConnectionResult.Failed(0x35)), new RecordingRunner(), new Approval()).RunAsync(cts.Token));
    }
}
