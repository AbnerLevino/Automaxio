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
        Assert.NotEmpty(table.ClientPackage);
        Assert.NotEmpty(table.ServerPackage);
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
    public void Erro_conhecido_devolve_os_passos_da_regra_na_ordem()
    {
        var table = KnowledgeTable.Default;

        Assert.Equal(["printing.share.rpc-privacy-off", "printing.spooler.restart"], table.StepsFor(0x11B));
        Assert.Empty(table.StepsFor(0x12345));   // erro desconhecido: a tabela não inventa
    }

    [Fact]
    public void O_pacote_do_cliente_so_tem_passos_que_a_automacao_executa()
    {
        var table = KnowledgeTable.Default;

        Assert.All(table.ClientPackage, id => Assert.True(table.Step(id).Implemented));
        Assert.All(table.ServerPackage, id => Assert.True(table.Step(id).Implemented));
    }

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
          "steps": { "a": { "name": "A", "side": "client", "risk": "Low", "command": "c", "what": "w", "why": "y", "lowers": "l", "undo": "u", "implemented": true } },
          "rules": [ { "error": "0x5", "steps": ["a"] } ], "clientPackage": ["a"], "serverPackage": [] }
        """;

    [Fact]
    public void Json_minimo_valido_carrega() => Assert.Equal(1, KnowledgeTable.Parse(Minimal).Version);

    [Theory]
    [InlineData("\"steps\": { \"a\"", "\"steps\": { \"b\": { \"name\": \"B\", \"side\": \"client\", \"risk\": \"Low\", \"command\": \"c\", \"what\": \"w\", \"why\": \"y\", \"lowers\": \"l\", \"undo\": \"u\", \"implemented\": true }, \"a\"", "duas")]   // não deve falhar: passo extra é permitido
    public void Passo_extra_e_permitido(string from, string to, string _)
    {
        Assert.Equal(1, KnowledgeTable.Parse(Minimal.Replace(from, to)).Version);
    }

    [Fact]
    public void Regra_para_passo_inexistente_falha_ao_carregar() =>
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Minimal.Replace("\"steps\": [\"a\"]", "\"steps\": [\"x\"]")));

    [Fact]
    public void Duas_regras_para_o_mesmo_erro_falham() =>
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(
            Minimal.Replace("\"rules\": [ { \"error\": \"0x5\", \"steps\": [\"a\"] } ]",
                "\"rules\": [ { \"error\": \"0x5\", \"steps\": [\"a\"] }, { \"error\": \"0x05\", \"steps\": [\"a\"] } ]")));

    [Fact]
    public void Passo_sem_explicacao_falha_ao_carregar() =>
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Minimal.Replace("\"what\": \"w\"", "\"what\": \"\"")));

    [Fact]
    public void Passo_do_lado_errado_no_pacote_falha() =>
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Minimal.Replace("\"serverPackage\": []", "\"serverPackage\": [\"a\"]")));

    [Fact]
    public void Passo_ainda_nao_executado_nao_pode_estar_numa_regra() =>
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Minimal.Replace("\"implemented\": true", "\"implemented\": false")));

    [Fact]
    public void Json_quebrado_ou_sem_versao_falha()
    {
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse("{ nao e json"));
        Assert.Throws<InvalidDataException>(() => KnowledgeTable.Parse(Minimal.Replace("\"version\": 1", "\"version\": 0")));
    }
}

public class RulesTablePolicyTests
{
    private static readonly KnowledgeTable Table = KnowledgeTable.Default;
    private static RulesTablePolicy Policy => new(Table);
    private static IReadOnlySet<string> None => new HashSet<string>();

    [Fact]
    public void Erro_conhecido_na_primeira_falha_manda_os_passos_dele()
    {
        var next = Assert.IsType<NextStep.Targeted>(Policy.Decide(new PolicyState(0x11B, 0, false, None)));

        Assert.Equal(["printing.share.rpc-privacy-off", "printing.spooler.restart"], next.Steps);
        Assert.Equal(0x11B, next.Error);
    }

    [Fact]
    public void Nunca_repete_um_passo_ja_aplicado()
    {
        var applied = new HashSet<string> { "printing.share.rpc-privacy-off" };

        var next = Assert.IsType<NextStep.Targeted>(Policy.Decide(new PolicyState(0x709, 1, false, applied)));

        Assert.DoesNotContain("printing.share.rpc-privacy-off", next.Steps);
        Assert.Contains("printing.share.rpc-named-pipe", next.Steps);
    }

    [Fact]
    public void Depois_de_duas_rodadas_vai_para_o_pacote_com_o_que_falta()
    {
        var applied = new HashSet<string> { "printing.share.rpc-privacy-off", "printing.spooler.restart" };

        var next = Assert.IsType<NextStep.Package>(Policy.Decide(new PolicyState(0x5, 2, false, applied)));

        Assert.Equal(Table.ClientPackage.Where(s => !applied.Contains(s)), next.Steps);
    }

    [Fact]
    public void Erro_que_a_tabela_nao_conhece_vai_direto_ao_pacote_completo()
    {
        var next = Assert.IsType<NextStep.Package>(Policy.Decide(new PolicyState(0x12345, 0, false, None)));

        Assert.Equal(Table.ClientPackage, next.Steps);
    }

    [Fact]
    public void Sem_codigo_de_erro_tambem_vai_ao_pacote()
    {
        Assert.IsType<NextStep.Package>(Policy.Decide(new PolicyState(null, 0, false, None)));
    }

    [Fact]
    public void Acabou_o_pacote_sem_conectar_desiste()
    {
        var give = Assert.IsType<NextStep.GiveUp>(Policy.Decide(new PolicyState(0x35, 0, true, None)));

        Assert.Contains("continua falhando", give.Reason);
    }
}

public class ConnectionLoopTests
{
    private sealed class ScriptedConnector(params ConnectionResult[] results) : ISharedPrinterConnector
    {
        private readonly Queue<ConnectionResult> _results = new(results);
        public int Calls { get; private set; }

        public Task<ConnectionResult> TryConnectAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_results.Count > 1 ? _results.Dequeue() : _results.Peek());
        }
    }

    private sealed class RecordingRunner(params string[] cannotApply) : ISharingStepRunner
    {
        public List<string> Applied { get; } = [];

        public Task<StepResult> ApplyAsync(string stepId, CancellationToken cancellationToken)
        {
            if (cannotApply.Contains(stepId)) return Task.FromResult(new StepResult(false, "não deu"));
            Applied.Add(stepId);
            return Task.FromResult(new StepResult(true, "ok"));
        }
    }

    private sealed class Approval(bool yes = true) : IStepApproval
    {
        public List<NextStep> Asked { get; } = [];
        public Task<bool> ApproveAsync(NextStep step, CancellationToken cancellationToken)
        {
            Asked.Add(step);
            return Task.FromResult(yes);
        }
    }

    private static (ConnectionLoop Loop, List<ConnectAttempt> Seen) Build(
        ISharedPrinterConnector connector, ISharingStepRunner runner, IStepApproval approval)
    {
        var seen = new List<ConnectAttempt>();
        var loop = new ConnectionLoop(connector, runner, new RulesTablePolicy(KnowledgeTable.Default), approval, 9, new Progress<ConnectAttempt>(seen.Add));
        return (loop, seen);
    }

    [Fact]
    public async Task Conectou_de_primeira_nao_aplica_nada_nem_pede_aprovacao()
    {
        var runner = new RecordingRunner();
        var approval = new Approval();
        var (loop, _) = Build(new ScriptedConnector(ConnectionResult.Ok), runner, approval);

        var outcome = await loop.RunAsync();

        Assert.Equal(ConnectionStatus.Connected, outcome.Status);
        Assert.Single(outcome.Attempts);
        Assert.Empty(runner.Applied);
        Assert.Empty(approval.Asked);
    }

    [Fact]
    public async Task Erro_conhecido_aplica_o_comando_do_erro_e_conecta_na_segunda()
    {
        var runner = new RecordingRunner();
        var (loop, _) = Build(new ScriptedConnector(ConnectionResult.Failed(0x11B), ConnectionResult.Ok), runner, new Approval());

        var outcome = await loop.RunAsync();

        Assert.Equal(ConnectionStatus.Connected, outcome.Status);
        Assert.Equal(["printing.share.rpc-privacy-off", "printing.spooler.restart"], runner.Applied);
        Assert.Equal([SharingTimeline.Initial, SharingTimeline.Targeted], outcome.Attempts.Select(a => a.Phase));
        Assert.Equal(0x11B, outcome.Attempts[0].ErrorCode);
        Assert.Null(outcome.Attempts[1].ErrorCode);
        Assert.All(outcome.Attempts, a => Assert.Equal(9, a.TableVersion));
    }

    [Fact]
    public async Task Dois_erros_dirigidos_e_depois_o_pacote_que_para_no_primeiro_passo_que_conecta()
    {
        // 0x11B -> rodada 1; 0xBCB -> rodada 2; 0x5 -> pacote; o 1º passo do pacote que falta conecta.
        var connector = new ScriptedConnector(
            ConnectionResult.Failed(0x11B), ConnectionResult.Failed(0xBCB), ConnectionResult.Failed(0x5), ConnectionResult.Ok);
        var runner = new RecordingRunner();
        var approval = new Approval();
        var (loop, seen) = Build(connector, runner, approval);

        var outcome = await loop.RunAsync();

        Assert.Equal(ConnectionStatus.Connected, outcome.Status);
        Assert.Equal([SharingTimeline.Initial, SharingTimeline.Targeted, SharingTimeline.Targeted, SharingTimeline.Package],
            outcome.Attempts.Select(a => a.Phase));
        Assert.Equal(["printing.share.insecure-guest-on"], outcome.Attempts[^1].Applied);   // só o primeiro do pacote foi preciso
        Assert.DoesNotContain("printing.share.smb-signing-off", runner.Applied);              // e os seguintes nem foram aplicados
        Assert.Equal(2, approval.Asked.OfType<NextStep.Targeted>().Count());
        Assert.Single(approval.Asked.OfType<NextStep.Package>());                             // UMA aprovação para o pacote todo
        Assert.Equal(outcome.Attempts, seen);
    }

    [Fact]
    public async Task Erro_desconhecido_vai_ao_pacote_e_cada_tentativa_registra_o_passo_aplicado()
    {
        var connector = new ScriptedConnector(ConnectionResult.Failed(0x35));
        var runner = new RecordingRunner();
        var (loop, _) = Build(connector, runner, new Approval());

        var outcome = await loop.RunAsync();

        Assert.Equal(ConnectionStatus.Failed, outcome.Status);
        Assert.Equal(KnowledgeTable.Default.ClientPackage, runner.Applied);
        Assert.Equal(1 + KnowledgeTable.Default.ClientPackage.Count, outcome.Attempts.Count);   // a inicial + uma depois de cada passo
        Assert.All(outcome.Attempts.Skip(1), a => Assert.Single(a.Applied));
        Assert.Contains("continua falhando", outcome.Reason);
    }

    [Fact]
    public async Task Pessoa_que_recusa_nada_e_aplicado()
    {
        var runner = new RecordingRunner();
        var (loop, _) = Build(new ScriptedConnector(ConnectionResult.Failed(0x11B)), runner, new Approval(yes: false));

        var outcome = await loop.RunAsync();

        Assert.Equal(ConnectionStatus.Declined, outcome.Status);
        Assert.Empty(runner.Applied);
        Assert.Single(outcome.Attempts);
    }

    [Fact]
    public async Task Passo_que_nao_pode_ser_aplicado_e_pulado_sem_tentar_de_novo_a_toa()
    {
        // credential-save não tem credencial: não aplica. O resto do pacote segue.
        var connector = new ScriptedConnector(ConnectionResult.Failed(0x35));
        var runner = new RecordingRunner("printing.share.credential-save");
        var (loop, _) = Build(connector, runner, new Approval());

        var outcome = await loop.RunAsync();

        Assert.DoesNotContain("printing.share.credential-save", runner.Applied);
        Assert.DoesNotContain(outcome.Attempts, a => a.Applied.Contains("printing.share.credential-save"));
        Assert.Equal(KnowledgeTable.Default.ClientPackage.Count - 1, outcome.Applied.Count);
    }

    [Fact]
    public async Task Cancelar_interrompe_o_ciclo()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var (loop, _) = Build(new ScriptedConnector(ConnectionResult.Failed(0x35)), new RecordingRunner(), new Approval());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loop.RunAsync(cts.Token));
    }
}
