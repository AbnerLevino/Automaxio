using System.Security.AccessControl;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Platform.Windows.Elevation;

namespace AutomationPlatform.Tests;

/// <summary>
/// A evidência da instalação do driver: o log do Windows (com trechos REAIS copiados do setupapi.dev.log da máquina do ensaio),
/// o motivo de um 3010, o relatório do executor e o arquivo por onde ele volta à janela.
/// </summary>
public sealed class ElevatedEvidenceTests : IDisposable
{
    private const string Inf = @"C:\Program Files\Automaxion\drivers\argox-os-214-plus\argox.inf";
    private static readonly DriverPackage Package = DriverCatalog.Default.FindByAction(PrinterActionIds.InstallArgoxDriver)!.Package!;
    private static readonly string[] Install = ["--action", PrinterActionIds.InstallArgoxDriver];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "automaxion-evidence-" + Guid.NewGuid().ToString("N"));

    public ElevatedEvidenceTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, Package.Folder));
        File.WriteAllText(Path.Combine(_root, Package.RelativeInfPath), "[Version]");
        File.WriteAllText(Path.Combine(_root, Package.RelativeCatalogPath), "cat");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static string Stamp(DateTime at) => at.ToString("yyyy/MM/dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A instalação real de 2026-12-23 13:14:51 (resumida): SUCCESS, sem reinício.</summary>
    private static string ArgoxSection(DateTime at, string inf = Inf, params string[] extra) => string.Join("\n",
    [
        $">>>  [Driver Install (DrvSetupInstallDriver) - {inf.Replace("argox.inf", "Argox.inf")}]",
        $">>>  Section start {Stamp(at)}",
        $"      cmd: \"C:\\WINDOWS\\system32\\pnputil.exe\" /add-driver \"{inf}\" /install",
        "     dvs: Flags: 0x00000000",
        "     dvi:                {Install Device - USBPRINT\\ARGOX_OS-214_PLUS_PPLA_203DPI\\6&17105C67&0&USB002} 13:14:54.669",
        "     dvi:                     Device Status: 0x0180200a",
        .. extra,
        "     dvi:                                    Restart verified: USBPRINT\\ARGOX_OS-214_PLUS_PPLA_203DPI\\6&17105C67&0&USB002",
        "     dvi:                {Install Device - exit(0x00000000)} 13:15:04.205",
        $"<<<  Section end {Stamp(at.AddSeconds(13))}",
        "<<<  [Exit status: SUCCESS]",
        ""
    ]);

    /// <summary>O pedido de reinício real do Bluetooth Intel (2026-12-15 15:00:16), outra seção do mesmo log.</summary>
    private static string BluetoothSection(DateTime at) => string.Join("\n",
    [
        ">>>  [Device Install (UpdateDriverForPlugAndPlayDevices) - USB\\VID_8087&PID_0AAA&REV_0002]",
        $">>>  Section start {Stamp(at)}",
        "      cmd: C:\\WINDOWS\\System32\\svchost.exe -k DcomLaunch -p -s DeviceInstall",
        "     inf:                                    Reboot Required",
        "!    dvi:                     Driver requested reboot.",
        "!    dvi:                     Restart of device 'USB\\VID_8087&PID_0AAA\\5&20501FA&0&10' was skipped (NEEDREBOOT/NEEDRESTART).",
        $"<<<  Section end {Stamp(at.AddSeconds(2))}",
        "<<<  [Exit status: SUCCESS (REBOOT_REQUIRED)]",
        ""
    ]);

    // ---- Log do Windows ----

    [Fact]
    public void Instalacao_real_da_argox_sem_reinicio_so_traz_o_resultado()
    {
        var at = new DateTime(2026, 12, 23, 13, 14, 51, 5);

        var lines = SetupLogSection.RebootLines(ArgoxSection(at), Inf, at.AddSeconds(-1));

        Assert.Equal(["<<<  [Exit status: SUCCESS]"], lines);
        Assert.Equal(RebootCause.NotStated, RebootReasons.Classify(lines).Cause);
    }

    [Fact]
    public void Secao_de_outro_aparelho_nao_conta_como_a_da_instalacao()
    {
        var at = new DateTime(2026, 12, 23, 13, 14, 51, 5);
        var log = ArgoxSection(at) + BluetoothSection(at.AddSeconds(20));

        var lines = SetupLogSection.RebootLines(log, Inf, at.AddSeconds(-1));

        Assert.DoesNotContain(lines, l => l.Contains("Driver requested reboot"));
    }

    [Fact]
    public void Secao_antiga_da_mesma_inf_nao_conta()
    {
        var old = new DateTime(2026, 12, 9, 13, 24, 25, 678);
        var log = ArgoxSection(old, Inf, "!    dvi:                     Device required reboot: Query remove failed (install) 0x17: CR_REMOVE_VETOED.");

        Assert.Empty(SetupLogSection.RebootLines(log, Inf, new DateTime(2026, 12, 23, 13, 14, 50)));
    }

    [Fact]
    public void Ultima_secao_da_instalacao_e_a_que_vale_e_a_hora_do_fim_da_linha_sai()
    {
        var at = new DateTime(2026, 12, 23, 13, 14, 51, 5);
        var log = ArgoxSection(at) + ArgoxSection(at.AddSeconds(30), Inf,
            "!    dvi:                     Device required reboot: Query remove failed (install) 0x17: CR_REMOVE_VETOED. 13:15:30.001");

        var lines = SetupLogSection.RebootLines(log, Inf, at.AddSeconds(-1));

        Assert.Contains("!    dvi:                     Device required reboot: Query remove failed (install) 0x17: CR_REMOVE_VETOED.", lines);
    }

    [Theory]
    [InlineData("!    dvi:                     Device required reboot: Query remove failed (install) 0x17: CR_REMOVE_VETOED.", RebootCause.DeviceInUse)]
    [InlineData("!    dvi:                     Query-removal during install of 'USBPRINT\\X' was vetoed by 'USB\\Y' (veto type 6: PNP_VetoDevice).", RebootCause.DeviceInUse)]
    [InlineData("!    inf:                          File 'C:\\WINDOWS\\System32\\spool\\drivers\\x64\\3\\Seagull_V3_PrintDispatcher.dll' is missing or in use by untracked external source.", RebootCause.FilesInUse)]
    [InlineData("!    dvi:                          Device 'UEFI\\RES_{13D184D1}\\0' required reboot: Device has problem: 0x0e (CM_PROB_NEED_RESTART), problem status: 0xc00002d2.", RebootCause.DeviceNeedsRestart)]
    [InlineData("!    dvi:                     Driver requested reboot.", RebootCause.PackageRequested)]
    [InlineData("<<<  [Exit status: SUCCESS (REBOOT_REQUIRED)]", RebootCause.NotStated)]
    public void Motivo_do_reinicio_sai_da_frase_que_o_windows_escreveu(string line, RebootCause expected)
    {
        Assert.Equal(expected, RebootReasons.Classify([line]).Cause);
    }

    [Fact]
    public void Aparelho_em_uso_explica_mais_que_o_pacote_pediu()
    {
        var cause = RebootReasons.Classify(["     inf:                Reboot Required", "!    dvi: Device required reboot: Query remove failed : 0x17: CR_REMOVE_VETOED."]);

        Assert.Equal(RebootCause.DeviceInUse, cause.Cause);
    }

    [Fact]
    public void Driver_no_spooler_leitura_que_falha_e_nao_sei()
    {
        Assert.Null(DriverRegistration.IsRegistered(SourceResult<PrinterDriverInfo>.Fail(SourceStatus.Failed, "x"), Package.QueueDriver));
        Assert.True(DriverRegistration.IsRegistered(SourceResult<PrinterDriverInfo>.Ok([new(" argox os-214 PLUS series ppla", "Seagull", null, null)]), Package.QueueDriver));
        Assert.False(DriverRegistration.IsRegistered(SourceResult<PrinterDriverInfo>.Ok([new("Microsoft Print To PDF", null, null, null)]), Package.QueueDriver));
    }

    // ---- O executor ----

    private sealed class Installer(PnpUtilRun run) : IDriverPackageInstaller
    {
        public SignatureCheck VerifySignature(string catalogPath) => new(true, "Seagull Software, LLC", "ok");
        public Task<PnpUtilRun> AddAndInstallAsync(string infPath, CancellationToken cancellationToken) => Task.FromResult(run);
    }

    private sealed class Log(Func<string?> read) : ISetupLog
    {
        public string? Read() => read();
    }

    private sealed class SafeAcl : IAclReader
    {
        public IReadOnlyList<AclRule> Read(string path, bool isDirectory) => [new AclRule("S-1-5-32-544", FileSystemRights.FullControl, true)];
    }

    private sealed class UnsafeAcl : IAclReader
    {
        public IReadOnlyList<AclRule> Read(string path, bool isDirectory) => [new AclRule("S-1-5-32-545", FileSystemRights.Modify, true)];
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

    private ElevatedActionRunner Runner(PnpUtilRun run, ISetupLog? log = null, FakePrintSystemProvider? spooler = null) =>
        new(new NoServices(), new Elevated(),
            new DriverInstallParts(DriverCatalog.Default, new Installer(run), new SafeAcl(), _root, spooler ?? new FakePrintSystemProvider(), log));

    [Fact]
    public async Task Codigo_0_traz_a_saida_do_pnputil_e_o_driver_no_spooler()
    {
        var spooler = new FakePrintSystemProvider { Drivers = SourceResult<PrinterDriverInfo>.Ok([new(Package.QueueDriver, "Seagull", null, null)]) };

        var (code, report) = await Runner(new PnpUtilRun(0, "Pacote de driver adicionado com êxito."), spooler: spooler).RunWithReportAsync(Install, default);

        Assert.Equal(ElevatedProtocol.Done, code);
        Assert.Equal(0, report!.PnpUtilExitCode);
        Assert.True(report.DriverInSpooler);
        Assert.Null(report.RebootCause);
        var text = report.ToText();
        Assert.Contains("pnputil: código de saída 0.", text);
        Assert.Contains("registrado no spooler: sim", text);
        Assert.Contains("Pacote de driver adicionado com êxito.", text);
    }

    [Fact]
    public async Task Codigo_3010_nao_muda_o_caminho_e_traz_o_motivo_do_log()
    {
        var log = new Log(() => ArgoxSection(DateTime.Now, Path.GetFullPath(Path.Combine(_root, Package.RelativeInfPath)),
            "!    inf:                          File 'C:\\WINDOWS\\System32\\spool\\drivers\\x64\\3\\Seagull_V3_PrintDispatcher.dll' is missing or in use by untracked external source."));

        var (code, report) = await Runner(new PnpUtilRun(3010, "Reinicialização necessária."), log).RunWithReportAsync(Install, default);

        Assert.Equal(ElevatedProtocol.Done, code);   // instalou: segue para a conferência como o 0
        Assert.Equal(3010, report!.PnpUtilExitCode);
        Assert.Contains("arquivos do driver estavam em uso", report.RebootCause);
        Assert.Contains(report.SetupLogLines, l => l.Contains("Seagull_V3_PrintDispatcher.dll"));
        Assert.Contains("O pnputil devolveu 3010", report.ToText());
    }

    [Fact]
    public async Task Codigo_3010_sem_log_legivel_diz_que_o_motivo_nao_foi_dito()
    {
        var (code, report) = await Runner(new PnpUtilRun(3010, ""), new Log(() => null)).RunWithReportAsync(Install, default);

        Assert.Equal(ElevatedProtocol.Done, code);
        Assert.Contains("sem dizer o motivo", report!.RebootCause);
    }

    [Fact]
    public async Task Codigo_de_erro_do_pnputil_e_falha_com_a_saida_guardada()
    {
        var (code, report) = await Runner(new PnpUtilRun(5, "Acesso negado.")).RunWithReportAsync(Install, default);

        Assert.Equal(ElevatedProtocol.Failed, code);
        Assert.Contains("código de saída 5", report!.ToText());
        Assert.Contains("Acesso negado.", report.ToText());
        Assert.Null(report.DriverInSpooler);   // não instalou: nem lê o spooler
    }

    [Fact]
    public void Texto_do_relatorio_tem_limite()
    {
        var text = new ElevatedReport { PnpUtilExitCode = 0, PnpUtilOutput = new string('x', 10_000) }.ToText();

        Assert.Equal(ElevatedReport.MaxTextLength, text.Length);
    }

    // ---- O arquivo de resultado ----

    [Fact]
    public void Arquivo_de_resultado_vai_e_volta_na_pasta_protegida()
    {
        var id = Guid.NewGuid();
        var report = new ElevatedReport { PnpUtilExitCode = 3010, RebootCause = "x", SetupLogLines = ["a", "b"] };

        Assert.True(ElevatedResultFile.TryWrite(_root, id, report, new SafeAcl()));
        var back = ElevatedResultFile.TryRead(_root, id);

        Assert.Equal(3010, back!.PnpUtilExitCode);
        Assert.Equal(["a", "b"], back.SetupLogLines);
    }

    [Fact]
    public void Pasta_que_usuario_comum_altera_nao_recebe_o_arquivo()
    {
        var id = Guid.NewGuid();

        Assert.False(ElevatedResultFile.TryWrite(_root, id, new ElevatedReport(), new UnsafeAcl()));
        Assert.False(File.Exists(ElevatedResultFile.PathFor(_root, id)));
    }

    [Fact]
    public void Arquivo_ausente_ou_estragado_e_nulo_sem_excecao()
    {
        var id = Guid.NewGuid();
        Assert.Null(ElevatedResultFile.TryRead(_root, id));

        Directory.CreateDirectory(Path.Combine(_root, ElevatedResultFile.FolderName));
        File.WriteAllText(ElevatedResultFile.PathFor(_root, id), "{ não é json");
        Assert.Null(ElevatedResultFile.TryRead(_root, id));
    }

    // ---- O protocolo ----

    [Fact]
    public void Pedido_com_identificador_vai_e_volta_pela_linha_de_comando()
    {
        var id = Guid.NewGuid();
        var arguments = ElevatedProtocol.BuildArguments(PrinterActionIds.InstallArgoxDriver, null, id)!;

        Assert.Equal($"--action {PrinterActionIds.InstallArgoxDriver} --pedido {id:N}", arguments);
        Assert.Equal(id, ElevatedProtocol.Parse(arguments.Split(' '))!.RequestId);
    }

    [Theory]
    [InlineData("..\\..\\Windows\\x")]
    [InlineData("3F2504E0-4F89-11D3-9A0C-0305E82C3301")]   // com hífens
    [InlineData("3F2504E04F8911D39A0C0305E82C3301")]       // maiúsculas
    [InlineData("3f2504e04f8911d39a0c0305e82c330")]        // curto
    public void Identificador_fora_do_formato_recusa_o_pedido_inteiro(string id)
    {
        Assert.Null(ElevatedProtocol.Parse(["--action", PrinterActionIds.InstallArgoxDriver, "--pedido", id]));
    }

    [Fact]
    public void So_as_acoes_de_instalar_driver_trazem_evidencia()
    {
        Assert.True(ElevatedProtocol.ReportsEvidence(PrinterActionIds.InstallArgoxDriver));
        Assert.False(ElevatedProtocol.ReportsEvidence(PrinterActionIds.RestartSpooler));
    }

    [Fact]
    public async Task Executor_no_mesmo_processo_devolve_a_evidencia_na_memoria()
    {
        var executor = new InProcessElevatedExecutor(Runner(new PnpUtilRun(0, "ok do pnputil")));

        var result = await executor.RunAsync(PrinterActionIds.InstallArgoxDriver, new ActionTarget(), default);

        Assert.Equal(ExecutionOutcome.Done, result.Outcome);
        Assert.Contains("ok do pnputil", result.Output);
    }
}
