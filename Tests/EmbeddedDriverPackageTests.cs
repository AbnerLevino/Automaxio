using System.Security.AccessControl;
using System.Text;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Platform.Windows.Elevation;

namespace AutomationPlatform.Tests;

/// <summary>O pacote de driver que vem dentro do exe único: extraído para uma pasta nova, instalado por ali e apagado no fim.</summary>
public sealed class EmbeddedDriverPackageTests : IDisposable
{
    private static readonly string[] Install = ["--action", PrinterActionIds.InstallArgoxDriver];
    private static readonly DriverPackage Package = DriverCatalog.Default.FindByAction(PrinterActionIds.InstallArgoxDriver)!.Package!;

    private readonly string _base = Path.Combine(Path.GetTempPath(), "automaxion-embutido-" + Guid.NewGuid().ToString("N"));
    private string Beside => Path.Combine(_base, "ao-lado");

    public EmbeddedDriverPackageTests() => Directory.CreateDirectory(_base);

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { }
    }

    /// <summary>Arquivos "embutidos" em memória, por pasta do modelo.</summary>
    private sealed class MemoryFiles(string folder, Dictionary<string, string> files) : IEmbeddedPackageFiles
    {
        public IReadOnlyList<string> List(string f) => f == folder ? [.. files.Keys] : [];
        public Stream Open(string f, string relativePath) => new MemoryStream(Encoding.UTF8.GetBytes(files[relativePath]));
    }

    /// <summary>Pastas comuns dentro da pasta do teste; guarda o que criou e o que apagou.</summary>
    private sealed class TempFolders(string parent) : IProtectedFolderFactory
    {
        public List<string> Created { get; } = [];
        public List<string> Deleted { get; } = [];

        public string Create()
        {
            var path = Path.Combine(parent, "temp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            Created.Add(path);
            return path;
        }

        public void Delete(string path)
        {
            Deleted.Add(path);
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class FakeInstaller : IDriverPackageInstaller
    {
        public PnpUtilRun InstallResult { get; set; } = new(0, "Pacote de driver adicionado com êxito.");
        public List<string> Installed { get; } = [];
        public List<bool> InfExistedWhenInstalling { get; } = [];

        public SignatureCheck VerifySignature(string catalogPath) => new(true, "Seagull Software, LLC", "ok");

        public Task<PnpUtilRun> AddAndInstallAsync(string infPath, CancellationToken cancellationToken)
        {
            Installed.Add(infPath);
            InfExistedWhenInstalling.Add(File.Exists(infPath));
            return Task.FromResult(InstallResult);
        }
    }

    private sealed class SafeAcl : IAclReader
    {
        public IReadOnlyList<AclRule> Read(string path, bool isDirectory) => [new AclRule("S-1-5-32-544", FileSystemRights.FullControl, true)];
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

    private static Dictionary<string, string> ArgoxFiles() => new()
    {
        [Package.Inf] = "[Version]",
        [Package.Catalog] = "cat",
        [Path.Combine("x64", "Seagull_V3.dll")] = "dll"
    };

    private (ElevatedActionRunner Runner, FakeInstaller Installer, TempFolders Folders) Setup(Dictionary<string, string>? embedded)
    {
        var installer = new FakeInstaller();
        var folders = new TempFolders(_base);
        var extractor = embedded is null ? null : new EmbeddedDriverPackageExtractor(new MemoryFiles(Package.Folder, embedded), folders);
        var parts = new DriverInstallParts(DriverCatalog.Default, installer, new SafeAcl(), Beside, Embedded: extractor);
        return (new ElevatedActionRunner(new NoServices(), new Elevated(), parts), installer, folders);
    }

    [Fact]
    public async Task Sem_pasta_ao_lado_o_pacote_embutido_e_extraido_instalado_dali_e_apagado_no_fim()
    {
        var (runner, installer, folders) = Setup(ArgoxFiles());

        Assert.Equal(ElevatedProtocol.Done, await runner.RunAsync(Install, default));

        var temp = Assert.Single(folders.Created);
        Assert.Equal(Path.Combine(temp, Package.RelativeInfPath), Assert.Single(installer.Installed));
        Assert.True(Assert.Single(installer.InfExistedWhenInstalling));   // os arquivos estavam no disco na hora do pnputil
        Assert.Equal(temp, Assert.Single(folders.Deleted));
        Assert.False(Directory.Exists(temp));
    }

    [Fact]
    public async Task Com_a_pasta_ao_lado_o_embutido_nem_e_usado()
    {
        Directory.CreateDirectory(Path.Combine(Beside, Package.Folder));
        File.WriteAllText(Path.Combine(Beside, Package.RelativeInfPath), "[Version]");
        File.WriteAllText(Path.Combine(Beside, Package.RelativeCatalogPath), "cat");
        var (runner, installer, folders) = Setup(ArgoxFiles());

        Assert.Equal(ElevatedProtocol.Done, await runner.RunAsync(Install, default));

        Assert.Empty(folders.Created);
        Assert.Equal(Path.Combine(Beside, Package.RelativeInfPath), Assert.Single(installer.Installed));
    }

    [Fact]
    public async Task Sem_pasta_ao_lado_e_sem_nada_embutido_continua_pacote_ausente()
    {
        var (runner, installer, folders) = Setup([]);

        Assert.Equal(ElevatedProtocol.PackageMissing, await runner.RunAsync(Install, default));

        Assert.Empty(folders.Created);
        Assert.Empty(installer.Installed);
    }

    [Theory]
    [InlineData("..\\fora.dll")]
    [InlineData("x64\\..\\..\\fora.dll")]
    [InlineData("C:\\Windows\\fora.dll")]
    public async Task Arquivo_embutido_com_caminho_que_sai_da_pasta_e_recusado_sem_instalar_e_a_pasta_some(string name)
    {
        var files = ArgoxFiles();
        files[name] = "x";
        var (runner, installer, folders) = Setup(files);

        Assert.Equal(ElevatedProtocol.PackageNotTrusted, await runner.RunAsync(Install, default));

        Assert.Empty(installer.Installed);
        Assert.False(Directory.Exists(Assert.Single(folders.Created)));
        Assert.False(File.Exists(Path.Combine(_base, "fora.dll")));
    }

    [Fact]
    public async Task Pnputil_que_falha_tambem_apaga_a_pasta()
    {
        var (runner, installer, folders) = Setup(ArgoxFiles());
        installer.InstallResult = new PnpUtilRun(1, "falhou");

        Assert.Equal(ElevatedProtocol.Failed, await runner.RunAsync(Install, default));

        Assert.False(Directory.Exists(Assert.Single(folders.Created)));
    }

    [Fact]
    public void Exe_sem_recursos_nao_tem_pacote_embutido()
    {
        Assert.Empty(new ManifestPackageFiles(null).List(Package.Folder));
        Assert.Empty(new ManifestPackageFiles(typeof(EmbeddedDriverPackageTests).Assembly).List(Package.Folder));
    }
}
