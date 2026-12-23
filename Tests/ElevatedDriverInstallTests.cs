using System.Security.AccessControl;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Platform.Windows;
using AutomationPlatform.Platform.Windows.Elevation;

namespace AutomationPlatform.Tests;

/// <summary>O manipulador "instalar driver" do executor elevado, com o instalador e as permissões falsos e uma pasta real.</summary>
public sealed class ElevatedDriverInstallTests : IDisposable
{
    private static readonly string[] Install = ["--action", PrinterActionIds.InstallArgoxDriver];
    private static readonly DriverPackage Package = DriverCatalog.Default.FindByAction(PrinterActionIds.InstallArgoxDriver)!.Package!;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "automaxion-drivers-" + Guid.NewGuid().ToString("N"));

    public ElevatedDriverInstallTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, Package.Folder));
        File.WriteAllText(Path.Combine(_root, Package.RelativeInfPath), "[Version]");
        File.WriteAllText(Path.Combine(_root, Package.RelativeCatalogPath), "cat");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private sealed class FakeInstaller : IDriverPackageInstaller
    {
        public SignatureCheck Signature { get; set; } = new(true, "Seagull Software, LLC", "ok");
        public PnpUtilRun InstallResult { get; set; } = new(0, "Pacote de driver adicionado com êxito.");
        public List<string> Verified { get; } = [];
        public List<string> Installed { get; } = [];

        public SignatureCheck VerifySignature(string catalogPath)
        {
            Verified.Add(catalogPath);
            return Signature;
        }

        public Task<PnpUtilRun> AddAndInstallAsync(string infPath, CancellationToken cancellationToken)
        {
            Installed.Add(infPath);
            return Task.FromResult(InstallResult);
        }
    }

    /// <summary>Permissões falsas: "segura" = só administradores escrevem; senão, Usuários (S-1-5-32-545) podem escrever.</summary>
    private sealed class FakeAcl(bool safe) : IAclReader
    {
        public IReadOnlyList<AclRule> Read(string path, bool isDirectory) =>
            safe ? [new AclRule("S-1-5-32-544", FileSystemRights.FullControl, true)] : [new AclRule("S-1-5-32-545", FileSystemRights.Modify, true)];
    }

    private sealed class NoServices : IServiceControl
    {
        public Task<ServiceState?> GetStateAsync(string serviceName, CancellationToken cancellationToken) => throw new InvalidOperationException("não devia mexer em serviço");
        public Task<ControlResult> RestartAsync(string serviceName, CancellationToken cancellationToken) => throw new InvalidOperationException("não devia mexer em serviço");
    }

    private sealed class Probe(bool elevated) : IElevationProbe
    {
        public bool IsElevated { get; } = elevated;
    }

    private (ElevatedActionRunner Runner, FakeInstaller Installer) Setup(bool elevated = true, bool safeFolder = true, IDriverPackageSource? catalog = null)
    {
        var installer = new FakeInstaller();
        var parts = new DriverInstallParts(catalog ?? DriverCatalog.Default, installer, new FakeAcl(safeFolder), _root);
        return (new ElevatedActionRunner(new NoServices(), new Probe(elevated), parts), installer);
    }

    [Fact]
    public async Task Pacote_presente_protegido_e_assinado_pelo_signatario_certo_e_instalado()
    {
        var (runner, installer) = Setup();

        Assert.Equal(ElevatedProtocol.Done, await runner.RunAsync(Install, default));

        Assert.Equal(Path.Combine(_root, Package.RelativeCatalogPath), Assert.Single(installer.Verified));
        Assert.Equal(Path.Combine(_root, Package.RelativeInfPath), Assert.Single(installer.Installed));
    }

    [Fact]
    public async Task Sem_as_pecas_de_driver_a_acao_e_recusada()
    {
        var runner = new ElevatedActionRunner(new NoServices(), new Probe(true));

        Assert.Equal(ElevatedProtocol.Refused, await runner.RunAsync(Install, default));
    }

    [Fact]
    public async Task Parametro_de_impressora_e_recusado_sem_tocar_em_nada()
    {
        var (runner, installer) = Setup();

        var code = await runner.RunAsync([.. Install, "--printer", "Argox"], default);

        Assert.Equal(ElevatedProtocol.Refused, code);
        Assert.Empty(installer.Verified);
        Assert.Empty(installer.Installed);
    }

    [Fact]
    public async Task Sem_elevacao_nada_e_feito()
    {
        var (runner, installer) = Setup(elevated: false);

        Assert.Equal(ElevatedProtocol.NotElevated, await runner.RunAsync(Install, default));
        Assert.Empty(installer.Installed);
    }

    [Fact]
    public async Task Pacote_que_nao_esta_na_pasta_vira_pacote_ausente_e_nada_e_instalado()
    {
        var (runner, installer) = Setup();
        File.Delete(Path.Combine(_root, Package.RelativeInfPath));

        Assert.Equal(ElevatedProtocol.PackageMissing, await runner.RunAsync(Install, default));
        Assert.Empty(installer.Installed);
    }

    [Fact]
    public async Task Pasta_que_usuario_comum_altera_e_recusada_antes_de_conferir_a_assinatura()
    {
        var (runner, installer) = Setup(safeFolder: false);

        Assert.Equal(ElevatedProtocol.PackageNotTrusted, await runner.RunAsync(Install, default));
        Assert.Empty(installer.Verified);
        Assert.Empty(installer.Installed);
    }

    [Fact]
    public async Task Assinatura_invalida_nao_instala()
    {
        var (runner, installer) = Setup();
        installer.Signature = new SignatureCheck(false, "Seagull Software, LLC", "o Windows não aceitou");

        Assert.Equal(ElevatedProtocol.PackageNotTrusted, await runner.RunAsync(Install, default));
        Assert.Empty(installer.Installed);
    }

    [Theory]
    [InlineData("Seagull Software LLC")]      // parecido não basta
    [InlineData("seagull software, llc")]     // nem com outra caixa
    [InlineData("Microsoft Windows")]
    [InlineData(null)]
    public async Task Assinatura_valida_de_outro_signatario_nao_instala(string? signer)
    {
        var (runner, installer) = Setup();
        installer.Signature = new SignatureCheck(true, signer, "assinatura válida.");

        Assert.Equal(ElevatedProtocol.PackageNotTrusted, await runner.RunAsync(Install, default));
        Assert.Empty(installer.Installed);
    }

    [Fact]
    public async Task Falha_do_pnputil_vira_falha_e_nunca_sucesso()
    {
        var (runner, installer) = Setup();
        installer.InstallResult = new PnpUtilRun(5, "Acesso negado.");

        Assert.Equal(ElevatedProtocol.Failed, await runner.RunAsync(Install, default));
    }

    [Fact]
    public async Task Acao_na_lista_mas_sem_pacote_no_catalogo_e_recusada()
    {
        var empty = DriverCatalog.Parse("""{ "version": 1, "models": [] }""");
        var (runner, installer) = Setup(catalog: empty);

        Assert.Equal(ElevatedProtocol.Refused, await runner.RunAsync(Install, default));
        Assert.Empty(installer.Verified);
    }

    // ---------- protocolo, lançador e montagem ----------

    [Theory]
    [InlineData(ElevatedProtocol.PackageMissing, ExecutionOutcome.Failed, "não está na pasta")]
    [InlineData(ElevatedProtocol.PackageNotTrusted, ExecutionOutcome.Refused, "conferência de segurança")]
    public void Codigos_novos_viram_resultado_com_motivo_claro(int code, ExecutionOutcome outcome, string text)
    {
        var result = ElevatedProtocol.ToResult(code);

        Assert.Equal(outcome, result.Outcome);
        Assert.Contains(text, result.Detail);
        Assert.Contains("nada foi instalado", result.Detail);
    }

    [Fact]
    public void Instalar_driver_tem_tempo_limite_maior_que_as_outras_acoes()
    {
        Assert.Equal(ElevatedLaunchOptions.DriverInstallTimeout, ElevatedLaunchOptions.DefaultTimeoutFor(PrinterActionIds.InstallArgoxDriver));
        Assert.Equal(ElevatedLaunchOptions.DefaultTimeout, ElevatedLaunchOptions.DefaultTimeoutFor(PrinterActionIds.RestartSpooler));
        Assert.True(ElevatedLaunchOptions.DriverInstallTimeout > WindowsDriverPackageInstaller.PnpUtilTimeout);
    }

    [Fact]
    public void A_janela_recebe_a_acao_de_instalar_o_driver_da_argox()
    {
        var parts = PrintingComposition.CreateDemoGuidedParts("pausada")!;

        var install = Assert.Single(parts.Actions, a => a.Id == PrinterActionIds.InstallArgoxDriver);
        Assert.IsType<InstallDriverAction>(install);
    }

    [Fact]
    public async Task Demonstracao_argox_sem_fila_oferece_instalar_e_a_instalacao_simulada_resolve()
    {
        var parts = PrintingComposition.CreateDemoGuidedParts("usb-sem-fila-argox")!;
        var (_, analysis) = await parts.Scenario.AnalyzeAsync(new NullDiagnosticProgress(), CancellationToken.None, new EventLog());

        var cause = Assert.Single(analysis.Causes, c => c.Code == CauseCodes.ImpressoraNaoInstalada);
        Assert.Equal(PrinterActionIds.InstallArgoxDriver, cause.CandidateActionId);

        var install = parts.Actions.Single(a => a.Id == PrinterActionIds.InstallArgoxDriver);
        var record = await new AutomationPlatform.Engine.RemediationPipeline(new AutomationPlatform.Engine.InMemoryAuditLog())
            .RunAsync(install, new ActionTarget(), new FakeUserInteraction().WillConfirm(true));

        Assert.Equal(ActionStatus.Resolved, record.Status);
    }

    // ---------- conferência real da assinatura (WinVerifyTrust desta máquina) ----------

    [Fact]
    public void Arquivo_sem_assinatura_nunca_e_valido()
    {
        var path = Path.Combine(_root, "sem-assinatura.cat");
        File.WriteAllText(path, "não sou um catálogo assinado");

        Assert.False(new WindowsDriverPackageInstaller().VerifySignature(path).Valid);
    }

    [Fact]
    public void Arquivo_que_nao_existe_nunca_e_valido()
    {
        Assert.False(new WindowsDriverPackageInstaller().VerifySignature(Path.Combine(_root, "nao-existe.cat")).Valid);
    }

    [Fact]
    public void Catalogo_do_proprio_windows_e_valido_e_o_signatario_e_lido()
    {
        // Todo Windows tem catálogos assinados pela Microsoft no CatRoot: prova que o WinVerifyTrust aceita .cat e lê o signatário.
        var catRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "CatRoot", "{F750E6C3-38EE-11D1-85E5-00C04FC295EE}");
        var catalog = Directory.EnumerateFiles(catRoot, "*.cat").First();

        var check = new WindowsDriverPackageInstaller().VerifySignature(catalog);

        Assert.True(check.Valid, check.Detail);
        Assert.Contains("Microsoft", check.Signer);
    }

    [ArgoxInDriverStoreFact]
    public void O_catalogo_real_da_argox_tem_exatamente_o_signatario_cadastrado()
    {
        var check = new WindowsDriverPackageInstaller().VerifySignature(ArgoxInDriverStoreFactAttribute.CatalogPath!);

        Assert.True(check.Valid, check.Detail);
        Assert.Equal(Package.Signer, check.Signer);
    }
}

/// <summary>Roda só onde o pacote da Argox está no repositório de drivers do Windows (a máquina do ensaio); nas outras, aparece como ignorado.</summary>
public sealed class ArgoxInDriverStoreFactAttribute : FactAttribute
{
    public static readonly string? CatalogPath = Find();

    public ArgoxInDriverStoreFactAttribute()
    {
        if (CatalogPath is null) Skip = "O pacote da Argox não está no repositório de drivers desta máquina.";
    }

    private static string? Find()
    {
        var repository = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "DriverStore", "FileRepository");
        try
        {
            return Directory.EnumerateDirectories(repository, "argox.inf_*")
                .Select(d => Path.Combine(d, "Argox.cat"))
                .FirstOrDefault(File.Exists);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
