using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Identification;
using AutomationPlatform.Platform.Windows;

namespace AutomationPlatform.Tests;

/// <summary>A identificação ligada à verificação "Dispositivos de impressão", ao relatório e ao --demo.</summary>
public class PrinterIdentificationCheckTests
{
    private const string Queue = "Argox OS-214 plus series PPLA";

    private static UsbPrintDeviceInfo Argox(bool present = true, int? error = 0) =>
        new("USB002", "Argox", present, null, null, error, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A");

    private static (GuidedWorld World, FakePrinterConnectionProvider Connection) Setup(string? driver = Queue, string port = "USB002")
    {
        var world = new GuidedWorld();
        world.Printers(new PrinterStateInfo(Queue, port, false, 3, 2, true, driver));
        var connection = new FakePrinterConnectionProvider { UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([Argox()]) };
        return (world, connection);
    }

    private static async Task<(PrintingSnapshot Snapshot, ScenarioAnalysis Analysis, EventLog Events)> Analyze(
        GuidedWorld world, FakePrinterConnectionProvider? connection)
    {
        var events = new EventLog();
        var (snapshot, analysis) = await NotPrintingScenario.Create(world.Sys, world.Dev, connection)
            .AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None, events);
        return (snapshot, analysis, events);
    }

    [Fact]
    public async Task A_verificacao_de_dispositivo_mostra_o_modelo_e_de_onde_veio()
    {
        var (world, connection) = Setup();

        var (snapshot, _, events) = await Analyze(world, connection);

        var finished = events.Of<StepFinished>().Single(s => s.Key == "device");
        Assert.Contains("modelo \"ARGOX OS-214 plus PP\"", finished.Detail!.ValueRead);
        Assert.Contains("ID que a própria impressora envia (IEEE 1284)", finished.Detail.ValueRead);
        Assert.Contains("Get-PnpDevice", finished.Detail.EquivalentCommand);
        Assert.Equal(IdentificationSource.Ieee1284, snapshot.Identification!.Printers.Single().Source);
    }

    [Fact]
    public async Task Sem_provedor_de_conexao_a_verificacao_continua_como_era()
    {
        var (world, _) = Setup();

        var (snapshot, _, events) = await Analyze(world, connection: null);

        Assert.Null(snapshot.Identification);
        Assert.DoesNotContain(events.Of<ConnectionChecked>(), _ => true);
        Assert.DoesNotContain("modelo", snapshot.DeviceError.Evidence.Select(e => e.Description).First());
    }

    [Fact]
    public async Task Cada_impressora_gera_um_fato_com_dados_para_o_relatorio()
    {
        var (world, connection) = Setup();

        var (_, _, events) = await Analyze(world, connection);

        var note = events.Of<ConnectionChecked>().Single();
        Assert.Equal("connection-check", note.Data["type"]);
        Assert.Equal("USB002", note.Data["port"]);
        Assert.Equal("Identified", note.Data["status"]);
        Assert.Equal("Ieee1284", note.Data["source"]);
        Assert.Equal("ARGOX OS-214 plus PP", note.Data["model"]);
        Assert.Equal("1664", note.Data["vid"]);
        Assert.Equal("019A", note.Data["pid"]);
    }

    [Fact]
    public async Task O_fato_vai_para_a_linha_do_tempo_como_observacao_tecnica_com_dados()
    {
        var (world, connection) = Setup();
        var timeline = new GuidedTimeline(TimeProvider.System);

        var events = timeline.Wrap(new EventLog());
        await NotPrintingScenario.Create(world.Sys, world.Dev, connection)
            .AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None, events);

        var entry = timeline.Snapshot().Single(e => e.Data is { } d && d.TryGetValue("type", out var t) && t == "connection-check");
        Assert.Equal(AutomationPlatform.Contracts.TimelineKind.TechnicalNote, entry.Kind);
        Assert.Equal("Identified", entry.Data!["status"]);
    }

    [Fact]
    public async Task Fila_diferente_do_usb_vira_aviso_e_nao_problema()
    {
        var (world, connection) = Setup(driver: "EPSON TM-T20X Receipt");

        var (snapshot, analysis, _) = await Analyze(world, connection);

        Assert.True(snapshot.Identification!.Printers.Single().QueueDisagrees);
        var finding = snapshot.DeviceError.Findings.Single();
        Assert.Equal(Severity.Medium, finding.Severity);
        Assert.Equal(CheckVerdict.Healthy, snapshot.DeviceError.Verdict);
        Assert.Contains("1 com a fila diferente do USB", snapshot.DeviceError.Summary);
        Assert.DoesNotContain(analysis.Causes, c => c.Code == CauseCodes.DeviceError);
    }

    [Fact]
    public async Task Impressora_usb_conectada_sem_driver_e_problema_e_vira_causa_de_dispositivo()
    {
        var (world, connection) = Setup();
        connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([]);
        connection.ProblemDevices = SourceResult<UsbProblemDeviceInfo>.Ok(
            [new UsbProblemDeviceInfo("Dispositivo desconhecido", "03F0", "0001", 28, LooksLikePrinter: true)]);

        var (snapshot, analysis, _) = await Analyze(world, connection);

        Assert.Equal(CheckVerdict.Problem, snapshot.DeviceError.Verdict);
        Assert.Contains("sem driver", snapshot.DeviceError.Summary);
        Assert.DoesNotContain("nada a avaliar", snapshot.DeviceError.Summary);
        Assert.DoesNotContain("0 de 0", snapshot.DeviceError.Summary);
        Assert.Equal(28, snapshot.DeviceError.Facts!.Single().ErrorCode);
        var cause = Assert.Single(analysis.Causes, c => c.Code == CauseCodes.DeviceError);
        Assert.Contains("os drivers do dispositivo não estão instalados", cause.Description);
        Assert.Contains("VID_03F0&PID_0001", snapshot.DeviceError.Evidence.Last().Description);
        Assert.Contains(snapshot.DeviceError.Recommendations, r => r.Text.Contains("não instala drivers"));
    }

    [Fact]
    public async Task Usb_com_erro_que_nao_e_impressora_e_ignorado()
    {
        var (world, connection) = Setup();
        connection.ProblemDevices = SourceResult<UsbProblemDeviceInfo>.Ok(
            [new UsbProblemDeviceInfo("USB-SERIAL CH340", "067B", "2303", 10, LooksLikePrinter: false)]);

        var (snapshot, _, _) = await Analyze(world, connection);

        Assert.Equal(CheckVerdict.Healthy, snapshot.DeviceError.Verdict);
        Assert.Empty(snapshot.Identification!.ProblemDevices);
        Assert.DoesNotContain(snapshot.DeviceError.Evidence, e => e.Description.Contains("CH340"));
    }

    [Fact]
    public async Task Dispositivo_desconectado_aparece_como_fato_sem_virar_problema()
    {
        var (world, connection) = Setup();
        connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([Argox(present: false, error: 45)]);

        var (snapshot, _, events) = await Analyze(world, connection);

        Assert.Equal(IdentificationStatus.Disconnected, snapshot.Identification!.Printers.Single().Status);
        Assert.Equal(CheckVerdict.Healthy, snapshot.DeviceError.Verdict);
        Assert.Contains("não está conectado", events.Of<StepFinished>().Single(s => s.Key == "device").Detail!.ValueRead);
    }

    [Fact]
    public async Task Fonte_que_falhou_nao_vira_conclusao()
    {
        var (world, connection) = Setup();
        connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Fail(SourceStatus.Unavailable, "erro da SetupAPI");

        var (snapshot, _, _) = await Analyze(world, connection);

        Assert.Empty(snapshot.Identification!.Printers);
        Assert.Contains("não foi possível ler", snapshot.DeviceError.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(snapshot.DeviceError.Sources, s => s.Status == SourceStatus.Unavailable);
    }

    [Fact]
    public async Task Sem_impressora_usb_nada_e_acrescentado()
    {
        var world = new GuidedWorld();
        world.Printers(GuidedWorld.Pdf(isDefault: true));
        var (snapshot, _, events) = await Analyze(world, new FakePrinterConnectionProvider());

        Assert.Empty(events.Of<ConnectionChecked>());
        Assert.DoesNotContain("Nenhuma impressora USB", snapshot.DeviceError.Summary);
    }

    // ---- --demo ----

    private static async Task<UsbIdentificationFacts> RunDemo(string scenario)
    {
        var demo = DemoPrintingProvider.Create(scenario)!;
        var (snapshot, _) = await NotPrintingScenario.Create(demo, demo, demo)
            .AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None);
        return snapshot.Identification!;
    }

    [Fact]
    public async Task Demo_mostra_um_modelo_identificado_e_outro_nao()
    {
        var identified = (await RunDemo("usb-identificada")).Printers.Single();
        var notIdentified = (await RunDemo("usb-nao-identificada")).Printers.Single();

        Assert.Equal(IdentificationStatus.Identified, identified.Status);
        Assert.Equal("HP LaserJet Pro M404", identified.Model);
        Assert.Equal(IdentificationStatus.NotIdentified, notIdentified.Status);
    }

    [Theory]
    [InlineData("usb-fila-diferente", IdentificationStatus.Identified, true)]
    [InlineData("usb-serial", IdentificationStatus.SerialBridge, false)]
    public async Task Demo_cobre_fila_diferente_e_usb_serial(string scenario, IdentificationStatus status, bool disagrees)
    {
        var printer = (await RunDemo(scenario)).Printers.Single();

        Assert.Equal(status, printer.Status);
        Assert.Equal(disagrees, printer.QueueDisagrees);
    }

    [Fact]
    public async Task Demo_sem_driver_traz_o_dispositivo_com_erro_28()
    {
        var facts = await RunDemo("usb-sem-driver");

        var device = Assert.Single(facts.ProblemDevices);
        Assert.Equal(28, device.ErrorCode);
        Assert.True(device.LooksLikePrinter);
    }

    [Fact]
    public void Todos_os_cenarios_de_demonstracao_novos_existem()
    {
        foreach (var name in new[] { "usb-identificada", "usb-nao-identificada", "usb-fila-diferente", "usb-sem-driver", "usb-serial" })
            Assert.NotNull(DemoPrintingProvider.Create(name));
    }

    // ---- Impressora identificada por USB, SEM fila nenhuma (o caso real do ensaio com a Argox) ----

    [Fact]
    public async Task Dispositivo_usb_identificado_sem_fila_e_problema_e_vira_causa_nova()
    {
        var world = new GuidedWorld();
        world.Printers(); // nenhuma fila: a Argox nunca teve driver/fila instalados
        var connection = new FakePrinterConnectionProvider { UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([Argox()]) };

        var (snapshot, analysis, _) = await Analyze(world, connection);

        Assert.Equal(CheckVerdict.Problem, snapshot.DeviceError.Verdict);
        Assert.Contains("sem fila instalada", snapshot.DeviceError.Summary);
        var orphan = Assert.Single(snapshot.Identification!.Orphans);
        Assert.True(orphan.Identified);
        var cause = Assert.Single(analysis.Causes, c => c.Code == CauseCodes.ImpressoraNaoInstalada);
        Assert.True(cause.IsBlocking);
        Assert.Equal(Confidence.Confirmed, cause.Confidence);
        Assert.Equal(PrinterActionIds.InstallArgoxDriver, cause.CandidateActionId);
    }

    [Fact]
    public async Task Modelo_identificado_sem_pacote_disponivel_vira_causa_sem_acao_candidata()
    {
        var world = new GuidedWorld();
        world.Printers();
        var connection = new FakePrinterConnectionProvider
        {
            UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok(
                [new UsbPrintDeviceInfo("USB003", "Epson", true, null, null, 0, [@"USBPRINT\EPSON_TM-T20X0000"], [], "04B8", "0202")])
        };

        var (_, analysis, _) = await Analyze(world, connection);

        var cause = Assert.Single(analysis.Causes, c => c.Code == CauseCodes.ImpressoraNaoInstalada);
        Assert.Null(cause.CandidateActionId);
        Assert.Contains("ainda não tem um pacote disponível", cause.Guidance);
    }

    [Fact]
    public async Task Orfao_nao_identificado_tambem_vira_causa_mas_com_confianca_menor_e_sem_acao()
    {
        var world = new GuidedWorld();
        world.Printers();
        var connection = new FakePrinterConnectionProvider
        {
            UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok(
                [new UsbPrintDeviceInfo("USB004", "Desconhecida", true, null, null, 0, [], [], null, null)])
        };

        var (_, analysis, _) = await Analyze(world, connection);

        var cause = Assert.Single(analysis.Causes, c => c.Code == CauseCodes.ImpressoraNaoInstalada);
        Assert.Equal(Confidence.Probable, cause.Confidence);
        Assert.Null(cause.CandidateActionId);
    }

    [Fact]
    public async Task Fila_existente_em_outra_porta_nao_impede_a_causa_do_orfao()
    {
        var (world, connection) = Setup(); // já tem uma fila "Argox" na porta USB002
        connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok(
            [Argox(), new UsbPrintDeviceInfo("USB005", "Outra", true, null, null, 0, [], [], null, null)]);

        var (_, analysis, _) = await Analyze(world, connection);

        Assert.Single(analysis.Causes, c => c.Code == CauseCodes.ImpressoraNaoInstalada);
        // a fila da Setup() já identifica normalmente; só o dispositivo da porta USB005 é órfão
        Assert.DoesNotContain(analysis.Causes, c => c.Code == CauseCodes.DeviceError);
    }
}

/// <summary>O cartão que fica à vista no quadro (o modelo não pode ficar só no "Ver mais").</summary>
public class ConnectionCardTests
{
    private static readonly PrinterIdentification Argox = new(
        "Argox", "USB002", IdentificationStatus.Identified, IdentificationSource.Ieee1284, Model: "ARGOX OS-214 plus PP",
        TextMayBeCut: true, QueueDriver: "Argox OS-214 plus series PPLA");

    [Fact]
    public void Modelo_lido_do_usb_vira_cartao_confirmado_com_o_modelo_em_destaque_e_o_aviso_do_corte()
    {
        var card = Argox.ToCard();

        Assert.Equal(ConnectionTone.Confirmed, card.Tone);
        Assert.Equal("ARGOX OS-214 plus PP", card.Headline);
        Assert.Equal("Lido do USB", card.Tag);
        Assert.Contains("ID que a própria impressora envia", card.Source);
        Assert.Contains("20 caracteres", card.Note);
    }

    [Fact]
    public void Fila_diferente_do_usb_vira_cartao_de_aviso()
    {
        var card = (Argox with { QueueDisagrees = true, QueueDriver = "EPSON TM-T20X Receipt" }).ToCard();

        Assert.Equal(ConnectionTone.Warning, card.Tone);
        Assert.Equal("Confira o driver", card.Tag);
        Assert.Contains("EPSON TM-T20X Receipt", card.Note);
    }

    [Fact]
    public void Modelo_so_pelo_driver_nao_se_apresenta_como_lido_do_usb()
    {
        var card = (Argox with { Source = IdentificationSource.QueueDriver, Model = "Argox OS-214 plus series PPLA", TextMayBeCut = false }).ToCard();

        Assert.Equal(ConnectionTone.Unknown, card.Tone);
        Assert.Equal("Só pelo nome do driver", card.Tag);
        Assert.Contains("Não consegui identificar o modelo pelo USB", card.Source);
    }

    [Theory]
    [InlineData(IdentificationStatus.NotIdentified, "Não consegui identificar o modelo pelo USB")]
    [InlineData(IdentificationStatus.Disconnected, "não está conectado agora")]
    [InlineData(IdentificationStatus.NotLinked, "não consegui ligar a fila")]
    [InlineData(IdentificationStatus.Ambiguous, "mais de um dispositivo")]
    [InlineData(IdentificationStatus.SerialBridge, "do chip, não da impressora")]
    public void Sem_modelo_o_cartao_diz_que_nao_identificou_e_por_que(IdentificationStatus status, string reason)
    {
        var card = new PrinterIdentification("Fila", "USB001", status).ToCard();

        Assert.Equal("Modelo não identificado", card.Headline);
        Assert.Equal(ConnectionTone.Unknown, card.Tone);
        Assert.Contains(reason, card.Source);
    }

    [Fact]
    public async Task O_evento_chega_com_o_cartao_e_o_quadro_o_guarda_e_o_substitui_por_impressora()
    {
        var world = new GuidedWorld();
        world.Printers(new PrinterStateInfo("Argox", "USB002", false, 3, 2, true, "Argox OS-214 plus series PPLA"));
        var connection = new FakePrinterConnectionProvider
        {
            UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok(
                [new UsbPrintDeviceInfo("USB002", "Argox", true, null, null, 0, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A")])
        };
        var events = new EventLog();
        await NotPrintingScenario.Create(world.Sys, world.Dev, connection).AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None, events);

        var board = new AutomationPlatform.Host.Desktop.Guided.GuidedBoard();
        foreach (var e in events.Events) board.Apply(e);

        var shown = Assert.Single(board.Connections);
        Assert.Equal("ARGOX OS-214 plus PP", shown.Headline);

        board.Apply(new ConnectionChecked("de novo", new Dictionary<string, string>(), shown with { Headline = "outro" }));
        Assert.Equal("outro", Assert.Single(board.Connections).Headline);
    }

    [Fact]
    public void Evento_sem_cartao_nao_muda_o_quadro()
    {
        var board = new AutomationPlatform.Host.Desktop.Guided.GuidedBoard();

        Assert.False(board.Apply(new ConnectionChecked("sem cartão", new Dictionary<string, string>())));
        Assert.Empty(board.Connections);
    }
}

/// <summary>A escolha da impressora vem ANTES das verificações, e a lista já diz o que cada fila é.</summary>
public class ChooseBeforeChecksTests
{
    private static GuidedWorld WorldWithArgox(out FakePrinterConnectionProvider connection)
    {
        var world = new GuidedWorld();
        world.Printers(new PrinterStateInfo("Argox", "USB002", false, 3, 2, true, "Argox OS-214 plus series PPLA"), GuidedWorld.Pdf());
        connection = new FakePrinterConnectionProvider
        {
            UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok(
                [new UsbPrintDeviceInfo("USB002", "Argox", true, null, null, 0, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A")])
        };
        return world;
    }

    private static async Task<(List<GuidedEvent> Events, IReadOnlyList<string> Offered)> Run(GuidedWorld world, FakePrinterConnectionProvider connection, string? choose)
    {
        var events = new EventLog();
        IReadOnlyList<string> offered = [];
        var user = new ScriptedChoice(choose, o => offered = o);
        var flow = new GuidedNotPrintingFlow(NotPrintingScenario.Create(world.Sys, world.Dev, connection),
            new AutomationPlatform.Engine.ActionCatalog([]), new AutomationPlatform.Engine.RemediationPipeline(new AutomationPlatform.Engine.InMemoryAuditLog()), user);
        await flow.RunAsync(events);
        return (events.Events, offered);
    }

    [Fact]
    public async Task A_pergunta_acontece_antes_da_primeira_verificacao_e_ja_mostra_o_modelo()
    {
        var world = WorldWithArgox(out var connection);

        var (events, offered) = await Run(world, connection, "Argox");

        var firstStep = events.FindIndex(e => e is StepStarted);
        var firstCard = events.FindIndex(e => e is ConnectionChecked);
        Assert.True(firstStep >= 0 && firstCard >= 0 && firstCard < firstStep, "o cartão do modelo vem antes das verificações");
        Assert.Contains("Argox — porta USB002 · modelo ARGOX OS-214 plus PP", offered);
        Assert.Contains("Microsoft Print to PDF (virtual)", offered);
    }

    [Fact]
    public async Task Virtuais_ficam_por_ultimo_na_lista()
    {
        var world = WorldWithArgox(out var connection);
        world.Printers(GuidedWorld.Pdf(), new PrinterStateInfo("Argox", "USB002", false, 3, 2, true, "Argox OS-214 plus series PPLA"));

        var (_, offered) = await Run(world, connection, "Argox");

        Assert.EndsWith("(virtual)", offered[^1]);
    }

    [Fact]
    public async Task O_cartao_do_modelo_nao_se_repete_na_verificacao()
    {
        var world = WorldWithArgox(out var connection);

        var (events, _) = await Run(world, connection, "Argox");

        Assert.Single(events.OfType<ConnectionChecked>());
    }

    [Fact]
    public async Task Cancelar_na_escolha_nao_verifica_nada_e_conclui_como_cancelado()
    {
        var world = WorldWithArgox(out var connection);

        var (events, _) = await Run(world, connection, choose: null);

        Assert.DoesNotContain(events, e => e is StepStarted);
        Assert.Contains(events.OfType<FlowClosed>(), c => c.Closing.Result == FlowResult.Cancelled);
    }

    [Fact]
    public async Task Impressora_identificada_sem_fila_aparece_como_opcao_para_escolher()
    {
        var world = new GuidedWorld();
        world.Printers(GuidedWorld.Pdf(isDefault: true)); // nenhuma fila física: só a virtual
        var connection = new FakePrinterConnectionProvider
        {
            UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok(
                [new UsbPrintDeviceInfo("USB002", "Argox", true, null, null, 0, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A")])
        };

        var (_, offered) = await Run(world, connection, choose: null); // cancela: só queremos ver o que foi oferecido

        Assert.Contains(offered, o => o.Contains("ARGOX OS-214 plus PP") && o.Contains("sem fila instalada"));
    }
}

/// <summary>Usuário falso: responde só à escolha das impressoras (marca a pedida, ou cancela com null) e anota o que foi oferecido.</summary>
internal sealed class ScriptedChoice(string? choose, Action<IReadOnlyList<string>> onOffered) : IUserInteraction
{
    public Task<bool> ConfirmAsync(ConfirmationPrompt prompt, CancellationToken ct) => Task.FromResult(false);
    public Task<Choice?> ChooseAsync(string question, IReadOnlyList<Choice> options, CancellationToken ct) => Task.FromResult<Choice?>(null);
    public Task<IReadOnlyList<Choice>?> ChooseManyAsync(string question, IReadOnlyList<Choice> options, CancellationToken ct)
    {
        onOffered(options.Select(o => o.Label).ToList());
        return Task.FromResult<IReadOnlyList<Choice>?>(choose is null ? null : [options.Single(o => o.Id == choose)]);
    }
    public Task<string?> AskTextAsync(TextPrompt prompt, CancellationToken ct) => Task.FromResult<string?>(null);
    public Task<PhysicalActionReply> RequestPhysicalActionAsync(string instruction, CancellationToken ct) => Task.FromResult(PhysicalActionReply.Skipped);
    public Task<ResolutionAnswer> AskIfResolvedAsync(string question, CancellationToken ct) => Task.FromResult(ResolutionAnswer.Worked);
}
