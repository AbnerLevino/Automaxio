using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Platform.Windows.Elevation;

namespace AutomationPlatform.Tests;

/// <summary>
/// Depois do pnputil: esperar a fila do Windows e só criar com a conferência "não encontrada". Windows falso: a cada espera de
/// 1 s o teste pode mudar as filas (como o Plug and Play faria).
/// </summary>
public class QueueProvisionerTests
{
    private const string Driver = "Argox OS-214 plus series PPLA";
    private static readonly DriverModel Argox = DriverCatalog.Default.FindByAction(PrinterActionIds.InstallArgoxDriver)!;

    private static UsbPrintDeviceInfo ArgoxDevice(string port = "USB002") =>
        new(port, "Argox", true, null, null, 0, [@"USBPRINT\ARGOX_OS-214_plus_PP8D5D"], [], "1664", "019A");

    private static PrinterStateInfo Queue(string name, string port, string driver = Driver) => new(name, port, false, 3, 2, false, driver);

    private sealed class FakeSetup(FakePrintSystemProvider system) : IPrintQueueSetup
    {
        public List<(string Name, string Driver, string Port)> Added { get; } = [];
        public List<string> Registered { get; } = [];
        public ControlResult AddResult { get; set; } = new(true);
        public ControlResult RegisterResult { get; set; } = new(true);
        public bool RegisterTakesEffect { get; set; } = true;

        public Task<ControlResult> RegisterDriverAsync(string driverName, CancellationToken cancellationToken)
        {
            Registered.Add(driverName);
            if (RegisterResult.Succeeded && RegisterTakesEffect)
                system.Drivers = SourceResult<PrinterDriverInfo>.Ok([.. system.Drivers.Items, new(driverName, "Seagull", null, null)]);
            return Task.FromResult(RegisterResult);
        }

        public Task<ControlResult> AddQueueAsync(string name, string driverName, string port, CancellationToken cancellationToken)
        {
            Added.Add((name, driverName, port));
            if (AddResult.Succeeded)
                system.PrinterStates = SourceResult<PrinterStateInfo>.Ok([.. system.PrinterStates.Items, Queue(name, port, driverName)]);
            return Task.FromResult(AddResult);
        }
    }

    private sealed class World
    {
        public FakePrintSystemProvider System { get; } = new();
        public FakePrinterConnectionProvider Connection { get; } = new() { UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([ArgoxDevice()]) };
        public FakeSetup Setup { get; }
        public int Waits { get; private set; }
        /// <summary>Roda a cada espera, com o número dela (1, 2, ...): é onde o "Windows" age.</summary>
        public Action<int>? OnWait { get; set; }

        public World(bool driverInSpooler = true)
        {
            Setup = new FakeSetup(System);
            if (driverInSpooler) System.Drivers = SourceResult<PrinterDriverInfo>.Ok([new(Driver, "Seagull", null, null)]);
        }

        public QueueProvisioner Provisioner() => new(System, Connection, Setup, (_, _) =>
        {
            Waits++;
            OnWait?.Invoke(Waits);
            return Task.CompletedTask;
        });

        public void Queues(params PrinterStateInfo[] queues) => System.PrinterStates = SourceResult<PrinterStateInfo>.Ok(queues);
    }

    [Fact]
    public async Task Fila_que_o_windows_cria_durante_a_espera_e_a_que_fica_e_nada_e_criado()
    {
        var world = new World();
        world.OnWait = n => { if (n == 3) world.Queues(Queue(Driver, "USB002")); };

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal(QueueProvisioning.CreatedByWindows, result.Outcome);
        Assert.Equal(3, world.Waits);
        Assert.Empty(world.Setup.Added);
    }

    [Fact]
    public async Task Fila_ja_pronta_nao_espera_nada()
    {
        var world = new World();
        world.Queues(Queue(Driver, "USB002"));

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal(QueueProvisioning.CreatedByWindows, result.Outcome);
        Assert.Equal(0, world.Waits);
    }

    [Fact]
    public async Task Sem_fila_depois_da_espera_cria_com_o_driver_do_catalogo_na_porta_detectada()
    {
        var world = new World();
        world.Queues(Queue("Microsoft Print to PDF", "PORTPROMPT:", "Microsoft Print To PDF"));

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal(QueueProvisioning.CreatedByAutomaxion, result.Outcome);
        Assert.Equal(20, world.Waits);   // 20 s, de 1 em 1
        Assert.Equal((Driver, Driver, "USB002"), Assert.Single(world.Setup.Added));
        Assert.Equal(ConferenceOutcome.Ready, result.Final.Outcome);
        Assert.Empty(world.Setup.Registered);   // o driver já estava no spooler
    }

    [Fact]
    public async Task A_porta_e_a_do_equipamento_nunca_uma_fixa()
    {
        var world = new World();
        world.Connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([ArgoxDevice("USB005")]);

        await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal("USB005", Assert.Single(world.Setup.Added).Port);
    }

    [Fact]
    public async Task Driver_fora_do_spooler_e_registrado_do_pacote_antes_de_criar()
    {
        var world = new World(driverInSpooler: false);

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal([Driver], world.Setup.Registered);
        Assert.Equal(QueueProvisioning.CreatedByAutomaxion, result.Outcome);
    }

    [Fact]
    public async Task Driver_que_nao_fica_no_spooler_nao_cria_fila()
    {
        var world = new World(driverInSpooler: false);
        world.Setup.RegisterTakesEffect = false;

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal(QueueProvisioning.NotCreated, result.Outcome);
        Assert.Empty(world.Setup.Added);
        Assert.Contains("não ficou registrado no spooler", result.Detail);
    }

    [Fact]
    public async Task Fila_com_outro_driver_na_porta_nao_cria_nem_apaga()
    {
        var world = new World();
        world.Queues(Queue("Etiquetas", "USB002", "Generic / Text Only"));

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal(QueueProvisioning.LeftAlone, result.Outcome);
        Assert.Equal(ConferenceOutcome.DifferentDriver, result.Final.Outcome);
        Assert.Empty(world.Setup.Added);
        Assert.Equal(0, world.Waits);
    }

    [Fact]
    public async Task Duas_filas_na_porta_nao_cria_nem_apaga()
    {
        var world = new World();
        world.OnWait = n => { if (n == 2) world.Queues(Queue(Driver, "USB002"), Queue($"{Driver} (Cópia 1)", "USB002")); };

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal(QueueProvisioning.LeftAlone, result.Outcome);
        Assert.Equal(ConferenceOutcome.Duplicated, result.Final.Outcome);
        Assert.Empty(world.Setup.Added);
    }

    [Fact]
    public async Task Leitura_das_filas_que_falha_o_tempo_todo_nunca_cria()
    {
        var world = new World();
        world.System.PrinterStates = SourceResult<PrinterStateInfo>.Fail(SourceStatus.Failed, "WMI falhou");

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal(QueueProvisioning.LeftAlone, result.Outcome);
        Assert.Equal(ConferenceOutcome.Unreadable, result.Final.Outcome);
        Assert.Empty(world.Setup.Added);
    }

    [Fact]
    public async Task Leitura_que_falha_um_instante_e_volta_continua_esperando()
    {
        var world = new World();
        world.System.PrinterStates = SourceResult<PrinterStateInfo>.Fail(SourceStatus.Failed, "WMI falhou");
        world.OnWait = n => { if (n == 2) world.Queues(Queue(Driver, "USB002")); };

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal(QueueProvisioning.CreatedByWindows, result.Outcome);
    }

    [Fact]
    public async Task Equipamento_desconectado_nao_cria()
    {
        var world = new World();
        world.Connection.UsbDevices = SourceResult<UsbPrintDeviceInfo>.Ok([]);

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal(QueueProvisioning.LeftAlone, result.Outcome);
        Assert.Empty(world.Setup.Added);
    }

    [Fact]
    public async Task Nome_ocupado_em_outra_porta_ganha_a_porta_no_nome()
    {
        var world = new World();
        world.Queues(Queue(Driver, "USB001"));

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal($"{Driver} (USB002)", Assert.Single(world.Setup.Added).Name);
        Assert.Equal(QueueProvisioning.CreatedByAutomaxion, result.Outcome);
    }

    [Fact]
    public async Task Os_dois_nomes_ocupados_nao_cria()
    {
        var world = new World();
        world.Queues(Queue(Driver, "USB001"), Queue($"{Driver} (USB002)", "USB003"));

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal(QueueProvisioning.NotCreated, result.Outcome);
        Assert.Empty(world.Setup.Added);
    }

    [Fact]
    public async Task Windows_que_recusa_criar_vira_nao_criada_com_o_motivo()
    {
        var world = new World();
        world.Setup.AddResult = new ControlResult(false, "o Windows recusou (código 1797: driver desconhecido)");

        var result = await world.Provisioner().ProvisionAsync(Argox, default);

        Assert.Equal(QueueProvisioning.NotCreated, result.Outcome);
        Assert.Contains("1797", result.Detail);
    }

    [Fact]
    public void Nome_da_fila_nova_compara_sem_diferenciar_maiusculas()
    {
        Assert.Equal($"{Driver} (USB002)", QueueNaming.ForNewQueue([Queue(Driver.ToUpperInvariant(), "USB001")], Driver, "USB002"));
        Assert.Equal(Driver, QueueNaming.ForNewQueue([Queue("Outra", "USB001")], Driver, "USB002"));
    }

    // ---- No executor, na mesma aprovação do pnputil ----

    private sealed class Installer : IDriverPackageInstaller
    {
        public SignatureCheck VerifySignature(string catalogPath) => new(true, "Seagull Software, LLC", "ok");
        public Task<PnpUtilRun> AddAndInstallAsync(string infPath, CancellationToken cancellationToken) => Task.FromResult(new PnpUtilRun(0, "ok"));
    }

    private sealed class SafeAcl : IAclReader
    {
        public IReadOnlyList<AclRule> Read(string path, bool isDirectory) =>
            [new AclRule("S-1-5-32-544", System.Security.AccessControl.FileSystemRights.FullControl, true)];
    }

    private sealed class NoServices : IServiceControl
    {
        public Task<ServiceState?> GetStateAsync(string serviceName, CancellationToken cancellationToken) => throw new InvalidOperationException();
        public Task<ControlResult> RestartAsync(string serviceName, CancellationToken cancellationToken) => throw new InvalidOperationException();
    }

    private sealed class Elevated : IElevationProbe
    {
        public bool IsElevated => true;
    }

    [Fact]
    public async Task Executor_cria_a_fila_na_mesma_aprovacao_e_conta_no_relatorio()
    {
        var root = Path.Combine(Path.GetTempPath(), "automaxion-prov-" + Guid.NewGuid().ToString("N"));
        var package = Argox.Package!;
        Directory.CreateDirectory(Path.Combine(root, package.Folder));
        File.WriteAllText(Path.Combine(root, package.RelativeInfPath), "[Version]");
        File.WriteAllText(Path.Combine(root, package.RelativeCatalogPath), "cat");
        try
        {
            var world = new World();
            var parts = new DriverInstallParts(DriverCatalog.Default, new Installer(), new SafeAcl(), root,
                world.System, null, world.Connection, world.Setup, (_, _) => Task.CompletedTask);

            var (code, report) = await new ElevatedActionRunner(new NoServices(), new Elevated(), parts)
                .RunWithReportAsync(["--action", PrinterActionIds.InstallArgoxDriver], default);

            Assert.Equal(ElevatedProtocol.Done, code);
            Assert.Equal(nameof(QueueProvisioning.CreatedByAutomaxion), report!.QueueOutcome);
            Assert.Contains("criei 'Argox OS-214 plus series PPLA' na porta USB002", report.ToText());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
