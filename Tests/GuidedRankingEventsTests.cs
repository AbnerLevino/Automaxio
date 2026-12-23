using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Engine;

namespace AutomationPlatform.Tests;

/// <summary>Os eventos do quadro de verificação: o detalhe de cada verificação, o ranking das causas e o aviso de que uma correção rodou.</summary>
public class GuidedRankingEventsTests
{
    private sealed class Catalog(params IRemediationAction[] actions) : IActionCatalog
    {
        public IRemediationAction? Find(string actionId) => actions.FirstOrDefault(a => a.Id == actionId);
    }

    private static Task<DiagnosticReport> RunAsync(GuidedWorld world, EventLog events, FakeUserInteraction user, params IRemediationAction[] actions) =>
        new GuidedNotPrintingFlow(world.Scenario(), new Catalog(actions), new RemediationPipeline(new InMemoryAuditLog()), user).RunAsync(events);

    private static GuidedWorld Paused() =>
        new GuidedWorld().Printers(GuidedWorld.Usb("Impressora X", isDefault: true, extended: 8));

    // ---------- detalhe das verificações ----------

    [Fact]
    public async Task Cada_verificacao_termina_com_o_comando_equivalente_de_leitura()
    {
        var events = new EventLog();
        await new GuidedWorld().Scenario().AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None, events);

        var finished = events.Of<StepFinished>().ToList();
        Assert.Equal(7, finished.Count);
        foreach (var step in finished)
        {
            var detail = Assert.IsType<StepDetail>(step.Detail);
            Assert.StartsWith("Get-CimInstance", detail.EquivalentCommand);
            Assert.Contains("SELECT", detail.EquivalentCommand);   // só leitura: nenhum comando de mudança
            Assert.DoesNotContain("Set-", detail.EquivalentCommand);
            Assert.DoesNotContain("Restart-", detail.EquivalentCommand);
        }
    }

    [Fact]
    public async Task O_valor_lido_e_a_evidencia_da_verificacao()
    {
        var events = new EventLog();
        await new GuidedWorld().SpoolerIs(ServiceState.Stopped).Scenario()
            .AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None, events);

        var spooler = events.Of<StepFinished>().Single(f => f.Key == "spooler");
        Assert.Contains("Spooler", spooler.Detail!.ValueRead);
        Assert.Contains("Stopped", spooler.Detail.ValueRead);
    }

    // ---------- ranking das causas ----------

    [Fact]
    public async Task Fila_pausada_com_acao_no_catalogo_vira_uma_causa_ativa_que_o_programa_corrige()
    {
        var events = new EventLog();
        var user = new FakeUserInteraction().WillConfirm(false);

        await RunAsync(Paused(), events, user, new FixAction(PrinterActionIds.ResumePrinter, () => { }));

        var ranking = events.Of<CausesRanked>().First();
        var cause = Assert.Single(ranking.Causes);
        Assert.Equal(CauseCodes.PrinterPaused, cause.Code);
        Assert.Equal(CauseTreatment.Fix, cause.Treatment);
        Assert.Equal("state", cause.StepKey);
        Assert.True(cause.IsActive);
        Assert.True(cause.IsBlocking);
        Assert.Equal("Impressora X", cause.PrinterName);
    }

    [Fact]
    public async Task O_ranking_traz_todas_as_causas_na_ordem_e_so_a_principal_e_ativa()
    {
        var events = new EventLog();
        var world = Paused().SpoolerIs(ServiceState.Stopped);
        var user = new FakeUserInteraction().WillConfirm(false);

        await RunAsync(world, events, user, new FixAction(PrinterActionIds.RestartSpooler, () => { }));

        var ranking = events.Of<CausesRanked>().First();
        Assert.Equal([CauseCodes.SpoolerNotRunning, CauseCodes.PrinterPaused], ranking.Causes.Select(c => c.Code));
        Assert.Equal([true, false], ranking.Causes.Select(c => c.IsActive));
        Assert.Equal(["spooler", "state"], ranking.Causes.Select(c => c.StepKey));
        // O spooler tem ação no catálogo; a pausa não tem (o catálogo deste teste não traz "retomar").
        Assert.Equal([CauseTreatment.Fix, CauseTreatment.Support], ranking.Causes.Select(c => c.Treatment));
    }

    [Fact]
    public async Task Erro_do_equipamento_sem_acao_pede_uma_pessoa()
    {
        var events = new EventLog();
        var world = new GuidedWorld().Printers(GuidedWorld.Usb("Impressora X", isDefault: true, error: 8));
        var user = new FakeUserInteraction().WillDoPhysical(PhysicalActionReply.Skipped);

        await RunAsync(world, events, user);

        var cause = Assert.Single(events.Of<CausesRanked>().First().Causes);
        Assert.Equal(CauseCodes.EquipmentError, cause.Code);
        Assert.Equal(CauseTreatment.Person, cause.Treatment);
    }

    [Fact]
    public async Task Causa_sem_acao_nem_pessoa_vai_ao_suporte()
    {
        var events = new EventLog();
        var world = new GuidedWorld().Printers(GuidedWorld.Usb("Impressora X", isDefault: true, port: null));

        await RunAsync(world, events, new FakeUserInteraction());

        var cause = Assert.Single(events.Of<CausesRanked>().First().Causes);
        Assert.Equal(CauseCodes.PrinterNoPort, cause.Code);
        Assert.Equal(CauseTreatment.Support, cause.Treatment);
        Assert.Equal("port", cause.StepKey);
    }

    [Fact]
    public async Task Sem_causa_o_ranking_vem_vazio_antes_do_aviso_de_que_nada_foi_achado()
    {
        var events = new EventLog();
        var user = new FakeUserInteraction().WillConfirm(false).WillAnswerResolved(ResolutionAnswer.CannotTest);

        await RunAsync(new GuidedWorld(), events, user);

        var rankingAt = events.Events.FindIndex(e => e is CausesRanked);
        var noCauseAt = events.Events.FindIndex(e => e is NoCauseFound);
        Assert.True(rankingAt >= 0 && rankingAt < noCauseAt);
        Assert.Empty(((CausesRanked)events.Events[rankingAt]).Causes);
    }

    // ---------- correção ----------

    [Fact]
    public async Task Depois_de_corrigir_o_ranking_e_refeito_e_o_aviso_da_correcao_vem_antes_da_nova_rodada()
    {
        var events = new EventLog();
        var world = Paused();
        var user = new FakeUserInteraction().WillConfirm(true).WillAnswerResolved(ResolutionAnswer.Worked);

        await RunAsync(world, events, user, new FixAction(PrinterActionIds.ResumePrinter,
            () => world.Printers(GuidedWorld.Usb("Impressora X", isDefault: true))));

        var applied = events.Of<ActionApplied>().Single();
        Assert.Equal(PrinterActionIds.ResumePrinter, applied.ActionId);
        Assert.Equal("Impressora X", applied.PrinterName);

        var appliedAt = events.Events.IndexOf(applied);
        var secondRoundAt = events.Events.FindIndex(appliedAt, e => e is StepStarted { Key: "spooler" });
        Assert.True(secondRoundAt > appliedAt, "o aviso vem antes de a conferência recomeçar");

        var rankings = events.Of<CausesRanked>().ToList();
        Assert.Equal(2, rankings.Count);
        Assert.Single(rankings[0].Causes);
        Assert.Empty(rankings[1].Causes);
    }

    [Fact]
    public async Task Correcao_recusada_nao_avisa_que_rodou()
    {
        var events = new EventLog();
        var user = new FakeUserInteraction().WillConfirm(false);

        await RunAsync(Paused(), events, user, new FixAction(PrinterActionIds.ResumePrinter, () => { }));

        Assert.Empty(events.Of<ActionApplied>());
    }

    [Fact]
    public async Task O_relatorio_continua_na_versao_de_antes_os_eventos_novos_nao_entram_na_linha_do_tempo()
    {
        var events = new EventLog();
        var world = Paused();
        var user = new FakeUserInteraction().WillConfirm(true).WillAnswerResolved(ResolutionAnswer.Worked);

        var report = await RunAsync(world, events, user, new FixAction(PrinterActionIds.ResumePrinter,
            () => world.Printers(GuidedWorld.Usb("Impressora X", isDefault: true))));

        var kinds = Enum.GetNames<TimelineKind>();
        Assert.All(report.Timeline, entry => Assert.Contains(entry.Kind.ToString(), kinds));
        Assert.DoesNotContain(report.Timeline, e => e.Text.Contains("CausesRanked") || e.Text.Contains("ActionApplied"));
    }

    [Fact]
    public async Task Cada_verificacao_que_comeca_diz_quantas_a_rodada_tem()
    {
        var events = new EventLog();
        await new GuidedWorld().Scenario().AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None, events);

        var started = events.Of<StepStarted>().ToList();
        Assert.Equal(7, started.Count);
        Assert.All(started, s => Assert.Equal(started.Count, s.Total));
    }
}
