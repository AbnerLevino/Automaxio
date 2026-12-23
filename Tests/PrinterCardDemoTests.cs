using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Engine;
using AutomationPlatform.Host.Desktop.Chat;
using AutomationPlatform.Host.Desktop.Guided;
using AutomationPlatform.Platform.Windows;

namespace AutomationPlatform.Tests;

/// <summary>
/// Os cenários de demonstração do cartão ("--demo usb-sem-fila-argox" e "-admin"): as mesmas peças que a janela usa, sobre dados
/// falsos, passando pelo apresentador de verdade. Nada aqui toca no Windows.
/// </summary>
public class PrinterCardDemoTests
{
    private const string Queue = "Argox OS-214 plus series PPLA";

    private static Task<DiagnosticReport> RunAsync(string scenario, FakeGuidedScreen screen)
    {
        var parts = PrintingComposition.CreateDemoGuidedParts(scenario)!;
        return new GuidedPresenter(ChatPacing.Instant, new InMemoryReportSink())
            .RunAsync(user => new GuidedNotPrintingFlow(parts.Scenario, new ActionCatalog(parts.Actions),
                new RemediationPipeline(new InMemoryAuditLog()), user, installed: parts.Installed), screen, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Demonstracao_tem_as_pecas_do_cartao()
    {
        Assert.NotNull(PrintingComposition.CreateDemoGuidedParts("usb-sem-fila-argox")!.Installed);
        Assert.Contains("usb-sem-fila-argox-admin", DemoPrintingProvider.Scenarios.Keys);
    }

    [Fact]
    public async Task Pelo_apresentador_o_cartao_aparece_renomeia_marca_padrao_e_imprime_no_nome_novo()
    {
        var screen = new FakeGuidedScreen()
            .WillConfirm(true)
            .WillReviewCard(
                new PrinterCardReply(PrinterCardCommand.Save, "Etiquetas da loja", MakeDefault: true),
                new PrinterCardReply(PrinterCardCommand.PrintTestPage))
            .WillAnswerResolved(ResolutionAnswer.Worked);

        var report = await RunAsync("usb-sem-fila-argox", screen);

        Assert.Equal([$"card:{Queue}", "card:Etiquetas da loja"], screen.Log.Where(l => l.StartsWith("card:")));
        Assert.False(screen.Cards[0].RenameNeedsAdministrator);
        Assert.True(screen.Cards[1].IsDefault);
        Assert.Equal("Alterações salvas. Conferi no Windows.", screen.Cards[1].Message);
        Assert.Equal(
            [PrinterActionIds.InstallArgoxDriver, PrinterActionIds.RenamePrinter, PrinterActionIds.MakeDefaultFromCard, PrinterActionIds.PrintTestPage],
            report.Actions.Select(a => a.ActionId));
        Assert.Equal("Etiquetas da loja", report.Actions.Last().PrinterName);
        Assert.Equal(FlowResult.Resolved, report.Closing!.Result);
    }

    [Fact]
    public async Task No_cenario_admin_o_cartao_avisa_e_o_nome_vai_pelo_executor_simulado()
    {
        var screen = new FakeGuidedScreen()
            .WillConfirm(true)
            .WillReviewCard(new PrinterCardReply(PrinterCardCommand.Save, "Etiquetas"))
            .WillAnswerResolved(ResolutionAnswer.Worked);

        var report = await RunAsync("usb-sem-fila-argox-admin", screen);

        Assert.True(screen.Cards[0].RenameNeedsAdministrator);
        Assert.Equal("Etiquetas", screen.Cards[1].Name);
        var rename = report.Actions.Single(a => a.ActionId == PrinterActionIds.RenamePrinter);
        Assert.Equal(ActionLevel.N2, rename.Level);
        Assert.Equal(ActionStatus.Resolved, rename.Status);
    }

    [Fact]
    public async Task Depois_de_salvar_no_cartao_as_causas_sao_relidas_e_a_padrao_virtual_some()
    {
        // Defeito visto na janela: a causa "a padrão é virtual" continuava no quadro com a Argox já marcada como padrão.
        var parts = PrintingComposition.CreateDemoGuidedParts("usb-sem-fila-argox")!;
        var events = new EventLog();
        var user = new FakeUserInteraction()
            .WillChooseMany(["ARGOX OS-214 plus PP (sem fila, porta USB002)"])
            .WillConfirm(true)
            .WillReviewCard(new PrinterCardReply(PrinterCardCommand.Save, Queue, MakeDefault: true))
            .WillAnswerResolved(ResolutionAnswer.Worked);

        await new GuidedNotPrintingFlow(parts.Scenario, new ActionCatalog(parts.Actions), new RemediationPipeline(new InMemoryAuditLog()),
            user, installed: parts.Installed).RunAsync(events);

        var rounds = events.Of<CausesRanked>().ToList();
        Assert.Contains(rounds[^2].Causes, c => c.Code == CauseCodes.DefaultIsVirtual);   // depois de instalar: a padrão ainda era o PDF
        Assert.DoesNotContain(rounds[^1].Causes, c => c.Code == CauseCodes.DefaultIsVirtual);   // depois de salvar: relido, sumiu
    }

    [Fact]
    public async Task Salvar_recusado_nao_rele_as_verificacoes()
    {
        var parts = PrintingComposition.CreateDemoGuidedParts("usb-sem-fila-argox")!;
        var events = new EventLog();
        var user = new FakeUserInteraction()
            .WillChooseMany(["ARGOX OS-214 plus PP (sem fila, porta USB002)"])
            .WillConfirm(true)
            .WillReviewCard(new PrinterCardReply(PrinterCardCommand.Save, ""))
            .WillAnswerResolved(ResolutionAnswer.Worked);

        var withoutSave = await CountRoundsAsync(new FakeUserInteraction()
            .WillChooseMany(["ARGOX OS-214 plus PP (sem fila, porta USB002)"]).WillConfirm(true).WillAnswerResolved(ResolutionAnswer.Worked));
        await new GuidedNotPrintingFlow(parts.Scenario, new ActionCatalog(parts.Actions), new RemediationPipeline(new InMemoryAuditLog()),
            user, installed: parts.Installed).RunAsync(events);

        Assert.Equal(withoutSave, events.Of<CausesRanked>().Count());
    }

    private static async Task<int> CountRoundsAsync(FakeUserInteraction user)
    {
        var parts = PrintingComposition.CreateDemoGuidedParts("usb-sem-fila-argox")!;
        var events = new EventLog();
        await new GuidedNotPrintingFlow(parts.Scenario, new ActionCatalog(parts.Actions), new RemediationPipeline(new InMemoryAuditLog()),
            user, installed: parts.Installed).RunAsync(events);
        return events.Of<CausesRanked>().Count();
    }

    [Fact]
    public async Task Nome_de_outra_impressora_da_demonstracao_e_recusado()
    {
        var screen = new FakeGuidedScreen()
            .WillConfirm(true)
            .WillReviewCard(new PrinterCardReply(PrinterCardCommand.Save, "microsoft print to pdf"))
            .WillAnswerResolved(ResolutionAnswer.CannotTest);

        await RunAsync("usb-sem-fila-argox", screen);

        Assert.Equal("Já existe outra impressora com esse nome.", screen.Cards[1].Message);
        Assert.Equal(Queue, screen.Cards[1].Name);
    }
}
