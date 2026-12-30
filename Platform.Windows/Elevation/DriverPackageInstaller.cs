using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;

namespace AutomationPlatform.Platform.Windows.Elevation;

/// <summary>O que a conferência da assinatura achou. <paramref name="Signer"/> = o nome (CN) de quem assinou, quando deu para ler.</summary>
public sealed record SignatureCheck(bool Valid, string? Signer, string Detail);

/// <summary>
/// Instalação de pacote de driver. Uma porta pequena e nomeada, para o executor poder ser testado com uma versão falsa.
/// Nunca recebe comando livre: só o caminho de um .cat para conferir e o de um .inf para instalar.
/// </summary>
public interface IDriverPackageInstaller
{
    /// <summary>Confere a assinatura Authenticode do arquivo (.cat) pelo próprio Windows e diz quem assinou.</summary>
    SignatureCheck VerifySignature(string catalogPath);

    /// <summary><c>pnputil /add-driver "inf" /install</c>: põe o pacote no repositório de drivers e instala nos dispositivos que casam.</summary>
    Task<PnpUtilRun> AddAndInstallAsync(string infPath, CancellationToken cancellationToken);
}

/// <summary>
/// Como o pnputil terminou: o código de saída e TUDO o que ele escreveu, sem interpretar. <paramref name="ExitCode"/> null = ele
/// nem chegou a terminar (<paramref name="Failure"/> diz por quê). 0 e 3010 contam como instalado; o 3010 ("pede reinício")
/// não muda o caminho: quem decide é a conferência, que relê o Windows. Ele só é investigado (<see cref="SetupLogSection"/>).
/// </summary>
public sealed record PnpUtilRun(int? ExitCode, string Output, string? Failure = null)
{
    /// <summary>ERROR_SUCCESS_REBOOT_REQUIRED.</summary>
    public const int RebootRequired = 3010;

    public bool Installed => ExitCode is 0 or RebootRequired;
}

/// <summary>Lê o log de instalação de dispositivos do Windows. Uma porta pequena, para os testes usarem trechos reais copiados.</summary>
public interface ISetupLog
{
    /// <summary>O texto do log; null = não foi possível ler.</summary>
    string? Read();
}

/// <summary>O <c>%windir%\INF\setupapi.dev.log</c>, lido sem travar (o Windows continua escrevendo nele).</summary>
public sealed class WindowsSetupLog : ISetupLog
{
    public string? Read()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", "setupapi.dev.log");
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}

/// <summary>
/// Tudo de que o executor precisa para instalar drivers. <paramref name="Root"/> = a pasta <c>drivers\</c> ao lado do executor.
/// <paramref name="Spooler"/> = de onde ler os drivers do spooler depois de instalar; <paramref name="SetupLog"/> = o log do
/// Windows, lido só quando o pnputil devolve 3010. Null = não lê (a instalação acontece igual, com menos evidência).
/// <paramref name="Devices"/> e <paramref name="Queues"/> = o que espera e, só se a conferência disser "não encontrada", cria a
/// fila (<see cref="QueueProvisioner"/>); null = não espera nem cria (só o pnputil). <paramref name="Delay"/> = espera, para testes.
/// </summary>
public sealed record DriverInstallParts(
    IDriverPackageSource Catalog, IDriverPackageInstaller Installer, IAclReader Acl, string Root,
    IPrintSystemProvider? Spooler = null, ISetupLog? SetupLog = null,
    IPrinterConnectionProvider? Devices = null, IPrintQueueSetup? Queues = null, Func<TimeSpan, CancellationToken, Task>? Delay = null,
    EmbeddedDriverPackageExtractor? Embedded = null)
{
    /// <summary>A pasta <c>drivers\</c> mora ao lado do executor, que só roda de pasta protegida (<see cref="ExecutableTrust"/>).</summary>
    public static string DefaultRoot() => Path.Combine(AppContext.BaseDirectory, "drivers");

    /// <summary>Sem <c>drivers\</c> ao lado, o pacote pode vir de dentro do exe (<paramref name="Embedded"/>, só no exe único).</summary>
    public static DriverInstallParts CreateDefault() =>
        new(DriverCatalog.Default, new WindowsDriverPackageInstaller(), new WindowsAclReader(), DefaultRoot(),
            new WmiPrintSystemProvider(), new WindowsSetupLog(), new WindowsPrinterConnectionProvider(), new WindowsPrintQueueSetup(),
            Embedded: new EmbeddedDriverPackageExtractor(
                new ManifestPackageFiles(System.Reflection.Assembly.GetEntryAssembly()), new WindowsProtectedFolderFactory()));
}

/// <summary>
/// A versão real: <c>WinVerifyTrust</c> (a mesma API do <c>Get-AuthenticodeSignature</c> e do <c>signtool verify /pa</c>)
/// e o <c>pnputil.exe</c> do Windows, sempre pelo caminho em System32.
/// </summary>
public sealed class WindowsDriverPackageInstaller : IDriverPackageInstaller
{
    /// <summary>Tempo máximo do pnputil (o pacote da Argox tem ~99 MB).</summary>
    public static readonly TimeSpan PnpUtilTimeout = TimeSpan.FromMinutes(8);

    public SignatureCheck VerifySignature(string catalogPath) => WinTrust.Verify(catalogPath);

    public async Task<PnpUtilRun> AddAndInstallAsync(string infPath, CancellationToken cancellationToken)
    {
        var pnputil = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "pnputil.exe");
        var info = new ProcessStartInfo(pnputil)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        // ArgumentList: cada valor vai como um argumento só, sem montar linha de comando à mão.
        info.ArgumentList.Add("/add-driver");
        info.ArgumentList.Add(infPath);
        info.ArgumentList.Add("/install");

        Process? process;
        try { process = Process.Start(info); }
        catch (Win32Exception ex) { return new PnpUtilRun(null, "", $"o Windows não iniciou o pnputil: {ex.Message}"); }
        if (process is null) return new PnpUtilRun(null, "", "o Windows não iniciou o pnputil.");

        using (process)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(PnpUtilTimeout);
            // Linha por linha (não tudo no fim): cada linha também vai, ao vivo, para a tela de progresso.
            var text = new System.Text.StringBuilder();
            async Task Pump(StreamReader reader)
            {
                while (await reader.ReadLineAsync(timeout.Token) is { } line)
                {
                    lock (text) text.AppendLine(line);
                    ElevatedActivity.Report(ActivityStage.Install, line);
                }
            }
            var output = Pump(process.StandardOutput);
            var error = Pump(process.StandardError);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                await Task.WhenAll(output, error);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new PnpUtilRun(null, "", "o pnputil demorou demais e foi abandonado; confira o resultado.");
            }

            return new PnpUtilRun(process.ExitCode, text.ToString().Trim());
        }
    }
}

/// <summary>
/// A conferência Authenticode pelo Windows. Sem consulta de revogação na rede (a máquina do cliente pode estar sem internet):
/// confere a cadeia até uma raiz confiável e a integridade do arquivo. O signatário vem da MESMA cadeia que o Windows validou,
/// não de uma segunda leitura do arquivo.
/// </summary>
internal static class WinTrust
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    private const uint UiNone = 2;
    private const uint RevokeNone = 0;
    private const uint ChoiceFile = 1;
    private const uint StateActionVerify = 1;
    private const uint StateActionClose = 2;
    private const uint RevocationCheckNone = 0x00000010;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfo
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Data
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref Data data);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperProvDataFromStateData(IntPtr stateData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provData, uint signerIndex, [MarshalAs(UnmanagedType.Bool)] bool counterSigner, uint counterSignerIndex);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint certIndex);

    public static SignatureCheck Verify(string path)
    {
        if (!File.Exists(path)) return new SignatureCheck(false, null, "o arquivo não existe.");

        var file = new FileInfo { cbStruct = (uint)Marshal.SizeOf<FileInfo>(), pcwszFilePath = path };
        var filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
        Marshal.StructureToPtr(file, filePtr, false);
        var data = new Data
        {
            cbStruct = (uint)Marshal.SizeOf<Data>(), dwUIChoice = UiNone, fdwRevocationChecks = RevokeNone,
            dwUnionChoice = ChoiceFile, pFile = filePtr, dwStateAction = StateActionVerify, dwProvFlags = RevocationCheckNone
        };
        try
        {
            var status = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data);
            var signer = ReadSigner(data.hWVTStateData);
            return status == 0
                ? new SignatureCheck(true, signer, "assinatura válida.")
                : new SignatureCheck(false, signer, $"o Windows não aceitou a assinatura (0x{status:X8}).");
        }
        finally
        {
            data.dwStateAction = StateActionClose;
            WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data);
            Marshal.DestroyStructure<FileInfo>(filePtr);
            Marshal.FreeHGlobal(filePtr);
        }
    }

    /// <summary>O CN do certificado de quem assinou (o 1º da cadeia do 1º signatário); null = não deu para ler.</summary>
    private static string? ReadSigner(IntPtr stateData)
    {
        if (stateData == IntPtr.Zero) return null;
        var provData = WTHelperProvDataFromStateData(stateData);
        if (provData == IntPtr.Zero) return null;
        var signer = WTHelperGetProvSignerFromChain(provData, 0, false, 0);
        if (signer == IntPtr.Zero) return null;
        var provCert = WTHelperGetProvCertFromChain(signer, 0);
        if (provCert == IntPtr.Zero) return null;

        // CRYPT_PROVIDER_CERT { DWORD cbStruct; PCCERT_CONTEXT pCert; ... }: o ponteiro vem alinhado depois do DWORD.
        var certContext = Marshal.ReadIntPtr(provCert, IntPtr.Size);
        if (certContext == IntPtr.Zero) return null;
        using var certificate = new X509Certificate2(certContext);
        return certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
    }
}
