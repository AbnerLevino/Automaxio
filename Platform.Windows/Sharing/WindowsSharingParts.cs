using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Sharing;

namespace AutomationPlatform.Platform.Windows.Sharing;

/// <summary>
/// O lado da rede do cliente, pelas chamadas do próprio Windows: lista as impressoras compartilhadas do servidor
/// (<c>NetShareEnum</c>) e conecta a uma delas (<c>AddPrinterConnection</c>, que também instala o driver). O código de erro
/// que o Windows devolve é o "sensor" do ciclo: vai para a tabela de conhecimento sem virar texto.
/// <para><b>Ainda não foi exercitada em duas máquinas reais.</b></para>
/// </summary>
public sealed class Win32SharedPrinterNetwork : ISharedPrinterNetwork
{
    private const uint ShareTypePrintQueue = 1;
    private const uint ShareTypeMask = 0xFF;

    public Task<ShareListResult> ListPrintersAsync(string server, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var resume = 0;
        var code = NetShareEnum(@"\\" + server, 1, out var buffer, -1, out var entries, out _, ref resume);
        if (code != 0) return new ShareListResult([], code);
        try
        {
            var names = new List<string>();
            var size = Marshal.SizeOf<ShareInfo1>();
            for (var i = 0; i < entries; i++)
            {
                var info = Marshal.PtrToStructure<ShareInfo1>(buffer + i * size);
                if ((info.Type & ShareTypeMask) == ShareTypePrintQueue) names.Add(info.NetName);
            }
            return new ShareListResult(names);
        }
        finally { _ = NetApiBufferFree(buffer); }
    }, cancellationToken);

    public Task<ConnectionResult> ConnectAsync(string uncPath, CancellationToken cancellationToken) => Task.Run(() =>
        AddPrinterConnection(uncPath) ? ConnectionResult.Ok : ConnectionResult.Failed(Marshal.GetLastWin32Error()), cancellationToken);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShareInfo1
    {
        public string NetName;
        public uint Type;
        public string Remark;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(string server, int level, out IntPtr buffer, int preferredMaxLength, out int entries, out int total, ref int resume);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);

    [DllImport("winspool.drv", EntryPoint = "AddPrinterConnectionW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool AddPrinterConnection(string name);
}

/// <summary>Lê e liga o compartilhamento de uma fila pelo WMI (<c>Win32_Printer.Shared</c> e <c>ShareName</c>).</summary>
public sealed class WmiPrinterSharing : IPrinterSharing
{
    public Task<ShareState?> GetAsync(string printerName, CancellationToken cancellationToken) => Task.Run(() =>
    {
        using var printer = Find(printerName);
        return printer is null
            ? null
            : (ShareState?)new ShareState(Convert.ToBoolean(printer["Shared"], System.Globalization.CultureInfo.InvariantCulture), printer["ShareName"] as string);
    }, cancellationToken);

    public Task<ControlResult> EnableAsync(string printerName, string shareName, CancellationToken cancellationToken) => Task.Run(() =>
    {
        try
        {
            using var printer = Find(printerName);
            if (printer is null) return new ControlResult(false, $"não encontrei a impressora '{printerName}'.");
            printer["Shared"] = true;
            printer["ShareName"] = shareName;
            printer.Put();
            return new ControlResult(true);
        }
        catch (UnauthorizedAccessException ex) { return new ControlResult(false, ex.Message, AccessDenied: true); }
        catch (ManagementException ex) { return new ControlResult(false, $"{ex.ErrorCode}: {ex.Message}", AccessDenied: ex.ErrorCode == ManagementStatus.AccessDenied); }
    }, cancellationToken);

    // A validar no ensaio.
    public Task<ControlResult> DisableAsync(string printerName, CancellationToken cancellationToken) => Task.Run(() =>
    {
        try
        {
            using var printer = Find(printerName);
            if (printer is null) return new ControlResult(false, $"não encontrei a impressora '{printerName}'.");
            printer["Shared"] = false;
            printer.Put();
            return new ControlResult(true);
        }
        catch (UnauthorizedAccessException ex) { return new ControlResult(false, ex.Message, AccessDenied: true); }
        catch (ManagementException ex) { return new ControlResult(false, $"{ex.ErrorCode}: {ex.Message}", AccessDenied: ex.ErrorCode == ManagementStatus.AccessDenied); }
    }, cancellationToken);

    private static ManagementObject? Find(string printerName)
    {
        using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Printer WHERE Name = '{Escape(printerName)}'");
        foreach (ManagementObject printer in searcher.Get()) return printer;
        return null;
    }

    private static string Escape(string value) => value.Replace(@"\", @"\\").Replace("'", @"\'");
}

/// <summary>Nome do computador, endereços IPv4 da rede local e versão do Windows.</summary>
public sealed class WindowsNetworkInfo : INetworkInfo
{
    public string ComputerName => Environment.MachineName;

    public IReadOnlyList<string> Addresses => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Select(a => a.Address)
        .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254.", StringComparison.Ordinal))
        .Select(a => a.ToString()).Distinct().ToList();

    public string WindowsVersion => $"Windows {Environment.OSVersion.Version}";
}

/// <summary>
/// O histórico das mudanças em um arquivo (<c>%ProgramData%\Automaxion\historico-compartilhamento.json</c>), o mesmo qualquer
/// que seja a conta que aprovou o UAC, para o "Restaurar proteções" funcionar depois de fechar o programa. Grava por arquivo temporário e troca, como a caixa de saída. O arquivo guarda só valores
/// do registro, nomes e se a conta Convidado estava ativa: nunca senha. A restauração só aceita entradas que o catálogo conhece.
/// </summary>
public sealed class FileUndoJournal(string path) : IUndoJournal
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly object _lock = new();

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Automaxion", "historico-compartilhamento.json");

    public IReadOnlyList<JournalEntry> Entries
    {
        get { lock (_lock) return Load(); }
    }

    public void Add(JournalEntry entry)
    {
        lock (_lock) Save([.. Load(), entry]);
    }

    public void Replace(IReadOnlyList<JournalEntry> entries)
    {
        lock (_lock) Save(entries);
    }

    private List<JournalEntry> Load()
    {
        if (!File.Exists(path)) return [];
        try { return JsonSerializer.Deserialize<List<JournalEntry>>(File.ReadAllText(path), Options) ?? []; }
        catch (JsonException)
        {
            // Arquivo estragado: não restaura nada a partir dele, e o guarda à parte para a próxima gravação não apagá-lo.
            File.Move(path, $"{path}.corrompido-{DateTime.UtcNow:yyyyMMddHHmmssfff}");
            return [];
        }
    }

    private void Save(IReadOnlyList<JournalEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(entries, Options));
        File.Move(temp, path, overwrite: true);
    }
}
