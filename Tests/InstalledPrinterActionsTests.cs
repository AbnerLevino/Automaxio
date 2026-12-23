using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Engine;
using AutomationPlatform.Platform.Windows.Elevation;

namespace AutomationPlatform.Tests;

/// <summary>As regras do nome, renomear e "usar como padrão" (o que o cartão "Sua impressora está no Windows" muda).</summary>
public class InstalledPrinterActionsTests
{
    private const string Argox = "Argox OS-214 plus series PPLA";

    internal sealed class FakeSettings(FakePrintSystemProvider system) : IPrinterSettings
    {
        public bool? CanAdminister { get; set; } = true;
        public ControlResult RenameResult { get; set; } = new(true);
        public ControlResult DefaultResult { get; set; } = new(true);
        public List<(string From, string To)> Renamed { get; } = [];
        public List<string> Defaults { get; } = [];

        public Task<bool?> CanAdministerAsync(string printerName, CancellationToken cancellationToken) => Task.FromResult(CanAdminister);

        public Task<ControlResult> RenameAsync(string printerName, string newName, CancellationToken cancellationToken)
        {
            Renamed.Add((printerName, newName));
            if (RenameResult.Succeeded)
                system.PrinterStates = SourceResult<PrinterStateInfo>.Ok(
                    [.. system.PrinterStates.Items.Select(q => string.Equals(q.Name, printerName, StringComparison.OrdinalIgnoreCase) ? q with { Name = newName } : q)]);
            return Task.FromResult(RenameResult);
        }

        public Task<ControlResult> SetDefaultAsync(string printerName, CancellationToken cancellationToken)
        {
            Defaults.Add(printerName);
            if (DefaultResult.Succeeded)
                system.PrinterStates = SourceResult<PrinterStateInfo>.Ok(
                    [.. system.PrinterStates.Items.Select(q => q with { IsDefault = string.Equals(q.Name, printerName, StringComparison.OrdinalIgnoreCase) })]);
            return Task.FromResult(DefaultResult);
        }
    }

    private sealed class FakeElevated(FakeSettings settings) : IElevatedExecutor
    {
        public List<(string ActionId, ActionTarget Target)> Requests { get; } = [];

        public async Task<ExecutionResult> RunAsync(string actionId, ActionTarget target, CancellationToken cancellationToken)
        {
            Requests.Add((actionId, target));
            var result = await settings.RenameAsync(target.PrinterName!, target.NewName!, cancellationToken);
            return new ExecutionResult(result.Succeeded ? ExecutionOutcome.Done : ExecutionOutcome.Failed);
        }
    }

    private static (FakePrintSystemProvider System, FakeSettings Settings, FakeElevated Elevated) World()
    {
        var system = new FakePrintSystemProvider
        {
            PrinterStates = SourceResult<PrinterStateInfo>.Ok(
            [
                new(Argox, "USB002", false, 3, 2, false, Argox),
                new("Microsoft Print to PDF", "PORTPROMPT:", false, 3, 2, true, "Microsoft Print To PDF")
            ])
        };
        var settings = new FakeSettings(system);
        return (system, settings, new FakeElevated(settings));
    }

    private static Task<ActionRecord> Run(IRemediationAction action, ActionTarget target) =>
        new RemediationPipeline(new InMemoryAuditLog()).RunAsync(action, target, new FakeUserInteraction().WillConfirm(true));

    // ---- Regras do nome ----

    [Theory]
    [InlineData("", "O nome não pode ficar vazio.")]
    [InlineData("   ", "O nome não pode ficar vazio.")]
    [InlineData("Etiquetas\\Loja", "O nome não pode ter barra invertida (\\), vírgula nem aspas.")]
    [InlineData("Etiquetas, Loja", "O nome não pode ter barra invertida (\\), vírgula nem aspas.")]
    [InlineData("Etiquetas \"Loja\"", "O nome não pode ter barra invertida (\\), vírgula nem aspas.")]
    [InlineData("microsoft print to pdf", "Já existe outra impressora com esse nome.")]
    public void Nome_recusado_diz_por_que(string name, string problem)
    {
        Assert.Equal(problem, PrinterNameRules.Problem(name, Argox, [Argox, "Microsoft Print to PDF"]));
    }

    [Fact]
    public void Nome_longo_demais_e_recusado()
    {
        Assert.NotNull(PrinterNameRules.Problem(new string('a', PrinterNameRules.MaxLength + 1), Argox, [Argox]));
        Assert.Null(PrinterNameRules.Problem(new string('a', PrinterNameRules.MaxLength), Argox, [Argox]));
    }

    [Fact]
    public void Mesmo_nome_da_propria_impressora_nao_conta_como_repetido()
    {
        Assert.Null(PrinterNameRules.Problem("argox os-214 PLUS series ppla", Argox, [Argox, "Microsoft Print to PDF"]));
        Assert.Null(PrinterNameRules.Problem("  Etiquetas da loja  ", Argox, [Argox]));
    }

    // ---- Renomear ----

    [Fact]
    public async Task Renomear_como_usuario_comum_e_conferido_pela_leitura_nova()
    {
        var (system, settings, elevated) = World();

        var record = await Run(new RenamePrinterAction(system, settings, elevated, needsAdministrator: false), new(Argox, "  Etiquetas  "));

        Assert.Equal(ActionStatus.Resolved, record.Status);
        Assert.Equal(ActionLevel.N1, record.Level);
        Assert.Equal((Argox, "Etiquetas"), Assert.Single(settings.Renamed));
        Assert.Empty(elevated.Requests);
    }

    [Fact]
    public async Task Renomear_que_exige_administrador_vai_pelo_executor_e_e_n2()
    {
        var (system, settings, elevated) = World();
        var action = new RenamePrinterAction(system, settings, elevated, needsAdministrator: true);

        var record = await Run(action, new(Argox, "Etiquetas"));

        Assert.Equal(ActionStatus.Resolved, record.Status);
        Assert.Equal(ActionLevel.N2, record.Level);
        Assert.Contains("aprovação de um administrador", action.DescribeForConfirmation(new(Argox, "Etiquetas")));
        Assert.Equal(PrinterActionIds.RenamePrinter, Assert.Single(elevated.Requests).ActionId);
    }

    [Fact]
    public async Task Nome_repetido_nao_chega_ao_windows()
    {
        var (system, settings, elevated) = World();

        var record = await Run(new RenamePrinterAction(system, settings, elevated, false), new(Argox, "Microsoft Print to PDF"));

        Assert.Equal(ActionStatus.PreconditionFailed, record.Status);
        Assert.Empty(settings.Renamed);
    }

    [Fact]
    public async Task Windows_que_nega_como_usuario_comum_diz_que_precisa_de_administrador()
    {
        var (system, settings, elevated) = World();
        settings.RenameResult = new ControlResult(false, "código 5", AccessDenied: true);

        var record = await Run(new RenamePrinterAction(system, settings, elevated, false), new(Argox, "Etiquetas"));

        Assert.Equal(ActionStatus.ExecutionFailed, record.Status);
        Assert.Contains("administrador", record.Summary);
        Assert.Empty(elevated.Requests);   // nunca eleva por conta própria sem ter avisado antes
    }

    [Fact]
    public async Task Renomear_que_o_windows_nao_aplicou_nao_vira_resolvido()
    {
        var (system, _, elevated) = World();
        var lazy = new IgnoringSettings();

        var record = await Run(new RenamePrinterAction(system, lazy, elevated, false), new(Argox, "Etiquetas"));

        Assert.Equal(ActionStatus.NotResolved, record.Status);
    }

    private sealed class IgnoringSettings : IPrinterSettings
    {
        public Task<bool?> CanAdministerAsync(string printerName, CancellationToken cancellationToken) => Task.FromResult<bool?>(true);
        public Task<ControlResult> RenameAsync(string printerName, string newName, CancellationToken cancellationToken) => Task.FromResult(new ControlResult(true));
        public Task<ControlResult> SetDefaultAsync(string printerName, CancellationToken cancellationToken) => Task.FromResult(new ControlResult(true));
    }

    // ---- Usar como padrão ----

    [Fact]
    public async Task Usar_como_padrao_e_conferido_pela_leitura_nova()
    {
        var (system, settings, _) = World();

        var record = await Run(new MakeDefaultPrinterAction(system, settings), new(Argox));

        Assert.Equal(ActionStatus.Resolved, record.Status);
        Assert.Equal([Argox], settings.Defaults);
    }

    [Fact]
    public async Task Padrao_que_o_windows_nao_aplicou_nao_vira_resolvido()
    {
        var (system, _, _) = World();

        var record = await Run(new MakeDefaultPrinterAction(system, new IgnoringSettings()), new(Argox));

        Assert.Equal(ActionStatus.NotResolved, record.Status);
    }

    [Fact]
    public void Usar_como_padrao_do_cartao_nao_e_a_correcao_da_causa_sem_padrao()
    {
        Assert.NotEqual(PrinterActionIds.SetDefaultPrinter, PrinterActionIds.MakeDefaultFromCard);
    }

    // ---- Executor elevado: renomear ----

    private sealed class Elevated : IElevationProbe
    {
        public bool IsElevated => true;
    }

    private sealed class NoServices : IServiceControl
    {
        public Task<ServiceState?> GetStateAsync(string serviceName, CancellationToken cancellationToken) => throw new InvalidOperationException();
        public Task<ControlResult> RestartAsync(string serviceName, CancellationToken cancellationToken) => throw new InvalidOperationException();
    }

    private static (ElevatedActionRunner Runner, FakeSettings Settings) Executor()
    {
        var (system, settings, _) = World();
        return (new ElevatedActionRunner(new NoServices(), new Elevated(), null, new PrinterAdminParts(system, settings)), settings);
    }

    [Fact]
    public async Task Executor_renomeia_com_o_nome_validado_de_novo()
    {
        var (runner, settings) = Executor();

        var code = await runner.RunAsync(["--action", PrinterActionIds.RenamePrinter, "--printer", Argox, "--novo-nome", "Etiquetas"], default);

        Assert.Equal(ElevatedProtocol.Done, code);
        Assert.Equal((Argox, "Etiquetas"), Assert.Single(settings.Renamed));
    }

    [Theory]
    [InlineData("Microsoft Print to PDF")]   // repetido
    [InlineData("Etiquetas, Loja")]          // vírgula
    public async Task Executor_recusa_nome_que_a_regra_nao_aceita(string name)
    {
        var (runner, settings) = Executor();

        var code = await runner.RunAsync(["--action", PrinterActionIds.RenamePrinter, "--printer", Argox, "--novo-nome", name], default);

        Assert.Equal(ElevatedProtocol.Refused, code);
        Assert.Empty(settings.Renamed);
    }

    [Fact]
    public async Task Executor_nao_renomeia_fila_que_nao_existe()
    {
        var (runner, settings) = Executor();

        var code = await runner.RunAsync(["--action", PrinterActionIds.RenamePrinter, "--printer", "Outra", "--novo-nome", "Etiquetas"], default);

        Assert.Equal(ElevatedProtocol.PreconditionNotMet, code);
        Assert.Empty(settings.Renamed);
    }

    [Fact]
    public async Task Nome_novo_em_outra_acao_e_recusado()
    {
        var (runner, _) = Executor();

        Assert.Equal(ElevatedProtocol.Refused,
            await runner.RunAsync(["--action", PrinterActionIds.RestartSpooler, "--novo-nome", "Etiquetas"], default));
    }

    [Fact]
    public void Nome_novo_vai_e_volta_pela_linha_de_comando()
    {
        var arguments = ElevatedProtocol.BuildArguments(PrinterActionIds.RenamePrinter, Argox, null, "Etiquetas da loja");

        Assert.Equal($"--action {PrinterActionIds.RenamePrinter} --printer \"{Argox}\" --novo-nome \"Etiquetas da loja\"", arguments);
        Assert.Null(ElevatedProtocol.BuildArguments(PrinterActionIds.RenamePrinter, Argox, null, "com \"aspas\""));
        Assert.Equal("Etiquetas da loja",
            ElevatedProtocol.Parse(["--action", PrinterActionIds.RenamePrinter, "--printer", Argox, "--novo-nome", "Etiquetas da loja"])!.NewName);
    }
}
