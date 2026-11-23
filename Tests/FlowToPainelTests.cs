using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Engine;
using AutomationPlatform.Server.Api.Ingestion;
using AutomationPlatform.Server.Api.Tickets;

namespace AutomationPlatform.Tests;

/// <summary>
/// A costura entre as duas metades: o relatório que o fluxo guiado DE VERDADE produz, lido pelo servidor do painel.
/// Se o formato da linha do tempo mudar de um lado e não do outro, é aqui que quebra.
/// </summary>
public class FlowToPainelTests
{
    private sealed class Catalog(params IRemediationAction[] actions) : IActionCatalog
    {
        public IRemediationAction? Find(string actionId) => actions.FirstOrDefault(a => a.Id == actionId);
    }

    private static async Task<ReportFacts> FactsAsync(GuidedWorld world, FakeUserInteraction user, params IRemediationAction[] actions)
    {
        var report = await new GuidedNotPrintingFlow(world.Scenario(), new Catalog(actions), new RemediationPipeline(new InMemoryAuditLog()), user)
            .RunAsync(new EventLog());
        return ReportFacts.From(ReportSerializer.Deserialize(ReportSerializer.Serialize(report)));
    }

    [Fact]
    public async Task Impressora_pausada_corrigida_chega_como_resolvida_com_impressora_e_causa()
    {
        var world = new GuidedWorld();
        world.Printers(GuidedWorld.Usb("Elgin I9", isDefault: true, extended: 8));
        var user = new FakeUserInteraction().WillConfirm(true).WillAnswerResolved(ResolutionAnswer.Worked);
        var fix = new FixAction(PrinterActionIds.ResumePrinter, () => world.Printers(GuidedWorld.Usb("Elgin I9", isDefault: true)));

        var facts = await FactsAsync(world, user, fix);

        Assert.Equal("Elgin I9", facts.PrinterName);
        Assert.Equal(CauseCodes.PrinterPaused, facts.CauseCode);
        Assert.NotNull(facts.CauseTitle);
        Assert.Equal(AutomationResult.Resolved, facts.Result);
    }

    [Fact]
    public async Task Sem_causa_com_varias_impressoras_vale_a_que_o_usuario_escolheu()
    {
        var world = new GuidedWorld();
        // A padrão é a Zebra, mas o usuário diz que o problema é na Bematech: a escolha dele vale mais que a padrão.
        world.Printers(GuidedWorld.Pdf(), GuidedWorld.Usb("Zebra ZD220", isDefault: true), GuidedWorld.Usb("Bematech MP-4200 TH"));
        var user = new FakeUserInteraction().WillChoose("Bematech MP-4200 TH");

        var facts = await FactsAsync(world, user);

        Assert.Equal("Bematech MP-4200 TH", facts.PrinterName);
        Assert.Equal("Nenhuma causa encontrada", facts.CauseTitle);
        Assert.Equal(AutomationResult.Inconclusive, facts.Result);
    }

    [Fact]
    public async Task Cancelar_a_escolha_chega_como_cancelado_pelo_usuario()
    {
        var world = new GuidedWorld();
        world.Printers(GuidedWorld.Pdf(isDefault: true), GuidedWorld.Usb("A"), GuidedWorld.Usb("B"));

        var facts = await FactsAsync(world, new FakeUserInteraction().WillChoose((string?)null));

        Assert.Equal(AutomationResult.CancelledByUser, facts.Result);
        Assert.Equal(SupportStatus.CancelledByUser, ReportFacts.InitialStatus(facts.Result));
    }
}
