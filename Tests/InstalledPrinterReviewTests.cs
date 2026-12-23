using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Engine;

namespace AutomationPlatform.Tests;

/// <summary>
/// O cartão "Sua impressora está no Windows" no fluxo de verdade: a Argox conectada sem fila, a instalação (falsa) cria a fila e o
/// cartão aparece com o que a leitura nova trouxe; salvar renomeia/marca padrão e lê de novo; a página de teste sai pelo cartão.
/// </summary>
public class InstalledPrinterReviewTests
{
    private const string Queue = "Argox OS-214 plus series PPLA";
    private static readonly DriverModel Argox = DriverCatalog.Default.FindByAction(PrinterActionIds.InstallArgoxDriver)!;
    private const string ArgoxChoice = "ARGOX OS-214 plus PP (sem fila, porta USB002)";

    /// <summary>Executor falso: instalar cria a fila (não padrão) na USB002; renomear passa pelas configurações falsas.</summary>
    private sealed class Executor(GuidedWorld world, InstalledPrinterActionsTests.FakeSettings settings) : IElevatedExecutor
    {
        public List<(string ActionId, ActionTarget Target)> Requests { get; } = [];

        public async Task<ExecutionResult> RunAsync(string actionId, ActionTarget target, CancellationToken cancellationToken)
        {
            Requests.Add((actionId, target));
            if (actionId == PrinterActionIds.InstallArgoxDriver)
                world.Printers(new PrinterStateInfo(Queue, "USB002", false, 3, 2, false, Queue), GuidedWorld.Pdf(isDefault: true));
            if (actionId == PrinterActionIds.RenamePrinter)
                await settings.RenameAsync(target.PrinterName!, target.NewName!, cancellationToken);
            return new ExecutionResult(ExecutionOutcome.Done);
        }
    }

    private sealed class Kit
    {
        public GuidedWorld World { get; } = new();
        public FakePrinterConnectionProvider Connection { get; } = new();
        public InstalledPrinterActionsTests.FakeSettings Settings { get; }
        public Executor Elevated { get; }
        public FakePrinterControl Control { get; }
        public FakeUserInteraction User { get; } = new();
        public EventLog Events { get; } = new();

        public Kit()
        {
            World.Printers(GuidedWorld.Pdf(isDefault: true));
            Connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok(
                [new("USB002", "Argox", true, null, null, 0, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A")]);
            Settings = new InstalledPrinterActionsTests.FakeSettings(World.Sys);
            Elevated = new Executor(World, Settings);
            Control = new FakePrinterControl(World);
            User.WillChooseMany([ArgoxChoice]).WillConfirm(true);
        }

        public Task<DiagnosticReport> RunAsync(bool withCard = true) => new GuidedNotPrintingFlow(
            NotPrintingScenario.Create(World.Sys, World.Dev, Connection),
            new ActionCatalog([new InstallDriverAction(Argox, World.Sys, Connection, Elevated), new PrintTestPageAction(World.Sys, Control)]),
            new RemediationPipeline(new InMemoryAuditLog()), User,
            installed: withCard ? new InstalledPrinterTools(World.Sys, Connection, Settings, Elevated) : null).RunAsync(Events);
    }

    [Fact]
    public async Task Cartao_aparece_depois_da_instalacao_com_o_que_o_windows_mostra()
    {
        var kit = new Kit();
        kit.User.WillAnswerResolved(ResolutionAnswer.Worked);

        await kit.RunAsync();

        var card = Assert.Single(kit.User.Cards);
        Assert.Equal(Queue, card.Name);
        Assert.Equal("USB002", card.Port);
        Assert.Equal(Queue, card.Driver);
        Assert.Equal("Argox OS-214 plus", card.Model);
        Assert.False(card.IsDefault);
        Assert.False(card.RenameNeedsAdministrator);
        Assert.Null(card.Message);
    }

    [Fact]
    public async Task Salvar_renomeia_e_marca_padrao_e_o_cartao_volta_com_a_leitura_nova()
    {
        var kit = new Kit();
        kit.User.WillReviewCard(new PrinterCardReply(PrinterCardCommand.Save, "  Etiquetas da loja ", MakeDefault: true))
            .WillAnswerResolved(ResolutionAnswer.Worked);

        var report = await kit.RunAsync();

        Assert.Equal(2, kit.User.Cards.Count);
        var after = kit.User.Cards[1];
        Assert.Equal("Etiquetas da loja", after.Name);
        Assert.True(after.IsDefault);
        Assert.Equal("Alterações salvas. Conferi no Windows.", after.Message);
        Assert.False(after.MessageIsError);
        Assert.Equal([PrinterActionIds.InstallArgoxDriver, PrinterActionIds.RenamePrinter, PrinterActionIds.MakeDefaultFromCard],
            report.Actions.Select(a => a.ActionId));
        Assert.All(report.Actions, a => Assert.Equal(ActionStatus.Resolved, a.Status));
        Assert.DoesNotContain(kit.User.Confirmed, c => c.ActionId != PrinterActionIds.InstallArgoxDriver);   // o botão já foi a confirmação
    }

    [Fact]
    public async Task Nome_repetido_volta_com_o_motivo_e_nada_e_alterado()
    {
        var kit = new Kit();
        kit.User.WillReviewCard(new PrinterCardReply(PrinterCardCommand.Save, "Microsoft Print to PDF")).WillAnswerResolved(ResolutionAnswer.Worked);

        var report = await kit.RunAsync();

        Assert.Equal("Já existe outra impressora com esse nome.", kit.User.Cards[1].Message);
        Assert.True(kit.User.Cards[1].MessageIsError);
        Assert.Equal(Queue, kit.User.Cards[1].Name);
        Assert.Empty(kit.Settings.Renamed);
        Assert.Equal([PrinterActionIds.InstallArgoxDriver], report.Actions.Select(a => a.ActionId));
    }

    [Fact]
    public async Task Salvar_sem_mudar_nada_nao_chama_o_windows()
    {
        var kit = new Kit();
        kit.User.WillReviewCard(new PrinterCardReply(PrinterCardCommand.Save, Queue)).WillAnswerResolved(ResolutionAnswer.Worked);

        await kit.RunAsync();

        Assert.Equal("Nada mudou.", kit.User.Cards[1].Message);
        Assert.Empty(kit.Settings.Renamed);
        Assert.Empty(kit.Settings.Defaults);
    }

    [Fact]
    public async Task Sem_permissao_o_cartao_avisa_antes_e_o_nome_vai_pelo_executor()
    {
        var kit = new Kit();
        kit.Settings.CanAdminister = false;
        kit.User.WillReviewCard(new PrinterCardReply(PrinterCardCommand.Save, "Etiquetas")).WillAnswerResolved(ResolutionAnswer.Worked);

        var report = await kit.RunAsync();

        Assert.True(kit.User.Cards[0].RenameNeedsAdministrator);
        Assert.Contains(kit.Elevated.Requests, r => r.ActionId == PrinterActionIds.RenamePrinter && r.Target.NewName == "Etiquetas");
        Assert.Equal(ActionLevel.N2, report.Actions.Single(a => a.ActionId == PrinterActionIds.RenamePrinter).Level);
    }

    [Fact]
    public async Task Permissao_que_nao_deu_para_saber_conta_como_pede_administrador()
    {
        var kit = new Kit();
        kit.Settings.CanAdminister = null;
        kit.User.WillAnswerResolved(ResolutionAnswer.Worked);

        await kit.RunAsync();

        Assert.True(kit.User.Cards[0].RenameNeedsAdministrator);
    }

    [Fact]
    public async Task Pagina_de_teste_do_cartao_vai_para_o_nome_atual_e_fecha_pela_pagina()
    {
        var kit = new Kit();
        kit.User.WillReviewCard(
                new PrinterCardReply(PrinterCardCommand.Save, "Etiquetas"),
                new PrinterCardReply(PrinterCardCommand.PrintTestPage))
            .WillAnswerResolved(ResolutionAnswer.Worked);

        var report = await kit.RunAsync();

        Assert.Equal(["Etiquetas"], kit.Control.TestPages);
        Assert.Contains("A página de teste saiu", kit.User.Questions.Last());
        Assert.Equal(PrinterActionIds.PrintTestPage, report.Actions.Last().ActionId);
        Assert.DoesNotContain(kit.User.Confirmed, c => c.ActionId == PrinterActionIds.PrintTestPage);   // sem perguntar de novo
    }

    [Fact]
    public async Task Pagina_de_teste_que_falha_volta_ao_cartao_com_o_motivo()
    {
        var kit = new Kit();
        kit.Control.TestPageResult = new ControlResult(false, "o Windows recusou a impressão (código 5: acesso negado).");
        kit.User.WillReviewCard(new PrinterCardReply(PrinterCardCommand.PrintTestPage)).WillAnswerResolved(ResolutionAnswer.StillNotWorking);

        await kit.RunAsync();

        Assert.Equal(2, kit.User.Cards.Count);
        Assert.Contains("código 5: acesso negado", kit.User.Cards[1].Message);
        Assert.True(kit.User.Cards[1].MessageIsError);
    }

    [Fact]
    public async Task Seguir_sem_mexer_fecha_pela_pergunta_de_sempre_sem_outra_oferta_de_pagina()
    {
        var kit = new Kit();
        kit.User.WillAnswerResolved(ResolutionAnswer.Worked);

        var report = await kit.RunAsync();

        Assert.Equal([PrinterActionIds.InstallArgoxDriver], report.Actions.Select(a => a.ActionId));
        Assert.Empty(kit.Control.TestPages);
        Assert.Contains("voltou a funcionar", kit.User.Questions.Last());
    }

    [Fact]
    public async Task Cartao_entra_na_linha_do_tempo()
    {
        var kit = new Kit();
        kit.User.WillReviewCard(new PrinterCardReply(PrinterCardCommand.Save, "Etiquetas")).WillAnswerResolved(ResolutionAnswer.Worked);

        var report = await kit.RunAsync();

        Assert.Contains(report.Timeline, t => t.Kind == TimelineKind.Question && t.Text.StartsWith("Sua impressora está no Windows: 'Argox"));
        Assert.Contains(report.Timeline, t => t.Kind == TimelineKind.Answer && t.Text == "Salvar: nome 'Etiquetas'");
    }

    [Fact]
    public async Task Sem_as_pecas_do_cartao_o_fluxo_segue_como_antes()
    {
        var kit = new Kit();
        kit.User.WillConfirm(true).WillAnswerResolved(ResolutionAnswer.Worked);

        var report = await kit.RunAsync(withCard: false);

        Assert.Empty(kit.User.Cards);
        Assert.Equal([PrinterActionIds.InstallArgoxDriver, PrinterActionIds.PrintTestPage], report.Actions.Select(a => a.ActionId));
    }
}
