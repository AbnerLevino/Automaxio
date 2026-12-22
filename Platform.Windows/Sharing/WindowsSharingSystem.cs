using System.ComponentModel;
using System.Management;
using System.Runtime.InteropServices;
using AutomationPlatform.Diagnostics.Printing.Sharing;
using AutomationPlatform.Platform.Windows.Elevation;
using Microsoft.Win32;

namespace AutomationPlatform.Platform.Windows.Sharing;

/// <summary>
/// O Windows de verdade para os passos do compartilhamento: registro, conta Convidado, contas locais, Gerenciador de
/// Credenciais e o serviço de impressão. É a única classe que MUDA o computador nesse assunto, e cada método faz UMA coisa
/// fixa com valores que o catálogo já validou. O programa roda como administrador (ver o manifesto).
/// <para><b>Ainda não foi exercitada em uma máquina real:</b> as chaves e os efeitos são os do catálogo (semente); a validação
/// é o ensaio em duas máquinas.</para>
/// </summary>
public sealed class WindowsSharingSystem : ISharingSystem
{
    // ---------- registro (só HKLM) ----------

    public int? GetDword(string key, string name)
    {
        using var subKey = Registry.LocalMachine.OpenSubKey(LocalMachinePath(key));
        return subKey?.GetValue(name) is int value ? value : null;
    }

    public void SetDword(string key, string name, int value)
    {
        using var subKey = Registry.LocalMachine.CreateSubKey(LocalMachinePath(key), writable: true)
            ?? throw new IOException("não consegui abrir a chave do registro para gravar.");
        subKey.SetValue(name, value, RegistryValueKind.DWord);
    }

    public void DeleteValue(string key, string name)
    {
        using var subKey = Registry.LocalMachine.OpenSubKey(LocalMachinePath(key), writable: true);
        subKey?.DeleteValue(name, throwOnMissingValue: false);
    }

    private static string LocalMachinePath(string key) =>
        key.StartsWith(@"HKLM\", StringComparison.OrdinalIgnoreCase)
            ? key[5..]
            : throw new ArgumentException("só chaves de HKLM são permitidas.", nameof(key));

    // ---------- conta Convidado (a de RID 501, qualquer que seja o idioma do Windows) ----------

    public bool? IsGuestEnabled()
    {
        using var guest = FindGuest();
        return guest is null ? null : !Convert.ToBoolean(guest["Disabled"], System.Globalization.CultureInfo.InvariantCulture);
    }

    public void SetGuestEnabled(bool enabled)
    {
        using var guest = FindGuest() ?? throw new InvalidOperationException("o Windows não encontrou a conta Convidado.");
        guest["Disabled"] = !enabled;
        guest.Put();
    }

    private static ManagementObject? FindGuest()
    {
        using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_UserAccount WHERE LocalAccount = True AND SID LIKE 'S-1-5-21-%-501'");
        foreach (ManagementObject account in searcher.Get()) return account;
        return null;
    }

    // ---------- contas locais comuns ----------

    public bool UserExists(string name)
    {
        var code = NetUserGetInfo(null, name, 0, out var buffer);
        if (code == 0) _ = NetApiBufferFree(buffer);
        return code == 0;
    }

    public void CreateUser(string name, string password)
    {
        var info = new UserInfo1
        {
            Name = name, Password = password, Priv = UserPrivUser, Flags = UfScript | UfDontExpirePasswd,
            HomeDir = null!, Comment = "Conta criada pelo Automaxion só para imprimir pela rede.", ScriptPath = null!
        };
        var code = NetUserAdd(null, 1, ref info, out _);
        if (code != 0) throw new Win32Exception(code);
    }

    public void DeleteUser(string name)
    {
        var code = NetUserDel(null, name);
        if (code != 0) throw new Win32Exception(code);
    }

    // A validar no ensaio: NetUserSetInfo nível 1003 troca só a senha.
    public void SetUserPassword(string name, string password)
    {
        var info = new UserInfo1003 { Password = password };
        var code = NetUserSetInfo(null, name, 1003, ref info, out _);
        if (code != 0) throw new Win32Exception(code);
    }

    // ---------- conexões com o servidor (a validar no ensaio) ----------

    public int ClearConnections(string server)
    {
        var closed = 0;
        foreach (var target in new[] { $@"\\{server}\IPC$", $@"\\{server}" })
        {
            var code = WNetCancelConnection2(target, 0, false);
            if (code == 0) closed++;
            else if (code != ErrorNotConnected) throw new Win32Exception(code);
        }
        return closed;
    }

    // ---------- serviço Servidor e estado do spooler (a validar no ensaio) ----------

    public async Task<bool> RestartServerServiceAsync(CancellationToken cancellationToken) =>
        (await new WmiServiceControl().RestartAsync("LanmanServer", cancellationToken)).Succeeded;

    public bool IsSpoolerRunning()
    {
        using var spooler = FindService("Spooler");
        return spooler?["State"] as string == "Running";
    }

    // ---------- Gerenciador de Credenciais (a senha passa direto para o Windows) ----------

    public void WriteCredential(string target, string userName, string password)
    {
        var blob = Marshal.StringToCoTaskMemUni(password);
        try
        {
            var credential = new Credential
            {
                Type = CredTypeDomainPassword, TargetName = target, UserName = userName, Persist = CredPersistLocalMachine,
                CredentialBlob = blob, CredentialBlobSize = (uint)(password.Length * 2)
            };
            if (!CredWrite(ref credential, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(blob); }
    }

    public void DeleteCredential(string target)
    {
        if (!CredDelete(target, CredTypeDomainPassword, 0) && Marshal.GetLastWin32Error() is var error and not ErrorNotFound)
            throw new Win32Exception(error);
    }

    // ---------- serviço de impressão ----------

    public async Task<bool> RestartSpoolerAsync(CancellationToken cancellationToken) =>
        (await new WmiServiceControl().RestartAsync("Spooler", cancellationToken)).Succeeded;

    // ---------- firewall (grupos de regras, por tipo de rede) ----------

    private static readonly int[] ProfileBits = [1, 2, 4];   // domínio, privada, pública

    public int GetFirewallGroupProfiles(string group)
    {
        try
        {
            dynamic policy = FirewallPolicy();
            var mask = 0;
            foreach (var bit in ProfileBits)
                if ((bool)policy.IsRuleGroupEnabled(bit, group)) mask |= bit;
            return mask;
        }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException ex) { throw new InvalidOperationException($"o firewall do Windows não respondeu como esperado: {ex.Message}", ex); }
    }

    public void SetFirewallGroupProfiles(string group, int enabledProfiles)
    {
        try
        {
            dynamic policy = FirewallPolicy();
            foreach (var bit in ProfileBits) policy.EnableRuleGroup(bit, group, (enabledProfiles & bit) != 0);
        }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException ex) { throw new InvalidOperationException($"o firewall do Windows não respondeu como esperado: {ex.Message}", ex); }
    }

    private static object FirewallPolicy() =>
        Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2") ?? throw new InvalidOperationException("o firewall do Windows não está disponível."))!;

    // ---------- serviços (só os que o catálogo conhece: nomes fixos no código) ----------

    public int? GetServiceStartMode(string service)
    {
        using var found = FindService(service);
        return (found?["StartMode"] as string) switch { "Auto" => 2, "Manual" => 3, "Disabled" => 4, _ => null };
    }

    public void SetServiceStartMode(string service, int mode)
    {
        using var found = FindService(service) ?? throw new InvalidOperationException($"o Windows não encontrou o serviço {service}.");
        var code = Convert.ToUInt32(found.InvokeMethod("ChangeStartMode", [mode switch { 2 => "Automatic", 4 => "Disabled", _ => "Manual" }]), System.Globalization.CultureInfo.InvariantCulture);
        if (code != 0) throw new InvalidOperationException($"o Windows respondeu com o código {code} ao mudar o serviço {service}.");
    }

    public void StartService(string service)
    {
        using var found = FindService(service) ?? throw new InvalidOperationException($"o Windows não encontrou o serviço {service}.");
        if (found["State"] as string == "Running") return;
        var code = Convert.ToUInt32(found.InvokeMethod("StartService", null), System.Globalization.CultureInfo.InvariantCulture);
        if (code is not (0 or 10)) throw new InvalidOperationException($"o Windows respondeu com o código {code} ao ligar o serviço {service}.");   // 10 = já estava rodando
    }

    private static ManagementObject? FindService(string name)
    {
        using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Service WHERE Name = '{name.Replace("'", "''")}'");
        foreach (ManagementObject service in searcher.Get()) return service;
        return null;
    }

    // ---------- chamadas do Windows ----------

    private const int UserPrivUser = 1;
    private const int UfScript = 0x1;
    private const int UfDontExpirePasswd = 0x10000;
    private const uint CredTypeDomainPassword = 2;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;
    private const int ErrorNotConnected = 2250;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct UserInfo1003
    {
        public string Password;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetUserSetInfo(string? server, string name, int level, ref UserInfo1003 buffer, out int parameterError);

    [DllImport("mpr.dll", EntryPoint = "WNetCancelConnection2W", CharSet = CharSet.Unicode)]
    private static extern int WNetCancelConnection2(string name, int flags, bool force);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct UserInfo1
    {
        public string Name;
        public string Password;
        public int PasswordAge;
        public int Priv;
        public string HomeDir;
        public string Comment;
        public int Flags;
        public string ScriptPath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetUserAdd(string? server, int level, ref UserInfo1 buffer, out int parameterError);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetUserDel(string? server, string name);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetUserGetInfo(string? server, string name, int level, out IntPtr buffer);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);
}
