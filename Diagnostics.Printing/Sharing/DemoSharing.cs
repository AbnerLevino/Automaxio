using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>
/// O "Windows falso" do compartilhamento, só em memória: serve aos testes e ao modo demonstração. Nada toca o computador de
/// verdade. <see cref="DenyWrites"/> faz toda gravação falhar, para provar que o executor não afirma o que não conseguiu.
/// </summary>
public sealed class InMemorySharingSystem : ISharingSystem
{
    private readonly Dictionary<(string Key, string Name), int> _registry = new();
    private readonly HashSet<string> _users = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string User, string Password)> _credentials = new(StringComparer.OrdinalIgnoreCase);
    private bool? _guestEnabled = false;

    public bool DenyWrites { get; set; }
    public int SpoolerRestarts { get; private set; }
    public bool SpoolerRestartWorks { get; set; } = true;
    public IReadOnlyDictionary<string, (string User, string Password)> Credentials => _credentials;
    public IReadOnlyCollection<string> Users => _users;

    /// <summary>Define que a conta Convidado não existe neste computador falso.</summary>
    public void RemoveGuestAccount() => _guestEnabled = null;

    public int? GetDword(string key, string name) => _registry.TryGetValue((key, name), out var value) ? value : null;

    public void SetDword(string key, string name, int value)
    {
        Guard();
        _registry[(key, name)] = value;
    }

    public void DeleteValue(string key, string name)
    {
        Guard();
        _registry.Remove((key, name));
    }

    public bool? IsGuestEnabled() => _guestEnabled;

    public void SetGuestEnabled(bool enabled)
    {
        Guard();
        _guestEnabled = enabled;
    }

    public bool UserExists(string name) => _users.Contains(name);

    public void CreateUser(string name, string password)
    {
        Guard();
        _users.Add(name);
    }

    public void DeleteUser(string name)
    {
        Guard();
        _users.Remove(name);
    }

    public void SetUserPassword(string name, string password)
    {
        Guard();
        PasswordResets++;
    }

    public int PasswordResets { get; private set; }
    /// <summary>Quantas conexões antigas este computador falso tem abertas.</summary>
    public int OpenConnections { get; set; }
    public int ServerServiceRestarts { get; private set; }
    public bool SpoolerRunning { get; set; } = true;
    public bool IsSpoolerRunning() => SpoolerRunning;

    public int ClearConnections(string server)
    {
        Guard();
        var closed = OpenConnections;
        OpenConnections = 0;
        return closed;
    }

    public Task<bool> RestartServerServiceAsync(CancellationToken cancellationToken)
    {
        ServerServiceRestarts++;
        return Task.FromResult(true);
    }

    public void WriteCredential(string target, string userName, string password)
    {
        Guard();
        _credentials[target] = (userName, password);
    }

    public void DeleteCredential(string target)
    {
        Guard();
        _credentials.Remove(target);
    }

    private readonly Dictionary<string, int> _firewall = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _services = new(StringComparer.OrdinalIgnoreCase)
        { ["FDResPub"] = 3, ["SSDPSRV"] = 4, ["upnphost"] = 3, ["fdPHost"] = 3, ["LanmanServer"] = 2 };
    private readonly HashSet<string> _started = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Os serviços que foram ligados (StartService) neste computador falso.</summary>
    public IReadOnlyCollection<string> StartedServices => _started;

    public int GetFirewallGroupProfiles(string group) => _firewall.GetValueOrDefault(group);

    public void SetFirewallGroupProfiles(string group, int enabledProfiles)
    {
        Guard();
        _firewall[group] = enabledProfiles;
    }

    public int? GetServiceStartMode(string service) => _services.TryGetValue(service, out var mode) ? mode : null;

    public void SetServiceStartMode(string service, int mode)
    {
        Guard();
        _services[service] = mode;
    }

    public void StartService(string service)
    {
        Guard();
        _started.Add(service);
    }

    public Task<bool> RestartSpoolerAsync(CancellationToken cancellationToken)
    {
        if (SpoolerRestartWorks) SpoolerRestarts++;
        return Task.FromResult(SpoolerRestartWorks);
    }

    private void Guard()
    {
        if (DenyWrites) throw new UnauthorizedAccessException("acesso negado (computador falso).");
    }
}

/// <summary>
/// A rede falsa da demonstração: decide se a conexão funciona olhando o estado do <see cref="InMemorySharingSystem"/> (o que
/// os passos mudaram), então o ciclo inteiro roda de verdade, com erros que dependem do que a automação já fez.
/// Os cenários com o nome da situação (<c>445-fechada</c>, <c>dominio</c>...) ajustam também a sondagem falsa.
/// Cenários: <c>conecta</c> (de primeira), <c>rodada2</c> (bloqueio de Convidado, um grupo), <c>pacote</c> (erro desconhecido,
/// cai no pacote) e <c>falha</c> (problema no servidor: nunca conecta).
/// </summary>
/// <param name="local">O compartilhamento deste computador falso: é o que a lista devolve quando perguntam por ele mesmo.</param>
public sealed class DemoSharingNetwork(
    InMemorySharingSystem system, string scenario, DemoPrinterSharing? local = null, string localName = "SERVIDOR-DEMO") : ISharedPrinterNetwork
{
    public const string DefaultPrinter = "ELGIN-I7";
    public static readonly IReadOnlyList<string> Scenarios = 
    [
        "conecta", "rodada2", "pacote", "falha", "servidor-modo-conta", "cliente-24h2-convidado", "erro-lado-servidor",
        "445-fechada", "dominio", "named-pipe-sem-servidor-preparado"
    ];

    private int _attempts;

    /// <summary>Erra na primeira tentativa e conecta na seguinte: é o técnico que foi arrumar o computador da impressora.</summary>
    private ConnectionResult FailsOnce(int code) => ++_attempts == 1 ? ConnectionResult.Failed(code) : ConnectionResult.Ok;

    private const string LanmanKey = @"HKLM\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters";

    public Task<ShareListResult> ListPrintersAsync(string server, CancellationToken cancellationToken) =>
        local is not null && server.Equals(localName, StringComparison.OrdinalIgnoreCase)
            ? Task.FromResult(new ShareListResult(local.SharedNames))
            : Task.FromResult(scenario == "falha" ? new ShareListResult([], 0x35) : new ShareListResult([DefaultPrinter]));

    /// <summary>Um código que o catálogo não conhece, para a demonstração do pacote.</summary>
    private const int UnknownError = 0x7F;

    public Task<ConnectionResult> ConnectAsync(string uncPath, CancellationToken cancellationToken) => Task.FromResult(scenario switch
    {
        "conecta" or "servidor-modo-conta" or "445-fechada" or "dominio" => ConnectionResult.Ok,
        "erro-lado-servidor" => FailsOnce(0x43),
        "named-pipe-sem-servidor-preparado" => FailsOnce(0x709),
        _ when scenario != "falha" && system.GetDword(LanmanKey, "AllowInsecureGuestAuth") == 1 => ConnectionResult.Ok,
        "rodada2" or "cliente-24h2-convidado" => ConnectionResult.Failed(0x4F8),
        "pacote" => ConnectionResult.Failed(UnknownError),
        _ => ConnectionResult.Failed(0x35)
    });

    public static bool IsScenario(string? name) => name is not null && Scenarios.Contains(name);
}

/// <summary>Compartilhamento de impressoras falso: cada fila começa sem compartilhar.</summary>
public sealed class DemoPrinterSharing(params string[] printers) : IPrinterSharing
{
    private readonly Dictionary<string, ShareState> _state = printers.ToDictionary(p => p, _ => new ShareState(false, null), StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> SharedNames => _state.Values.Where(s => s.Shared).Select(s => s.ShareName!).ToList();

    public Task<ShareState?> GetAsync(string printerName, CancellationToken cancellationToken) =>
        Task.FromResult(_state.TryGetValue(printerName, out var state) ? state : null);

    public Task<ControlResult> EnableAsync(string printerName, string shareName, CancellationToken cancellationToken)
    {
        if (!_state.ContainsKey(printerName)) return Task.FromResult(new ControlResult(false, "impressora não encontrada."));
        _state[printerName] = new ShareState(true, shareName);
        return Task.FromResult(new ControlResult(true));
    }

    public Task<ControlResult> DisableAsync(string printerName, CancellationToken cancellationToken)
    {
        if (!_state.ContainsKey(printerName)) return Task.FromResult(new ControlResult(false, "impressora não encontrada."));
        _state[printerName] = new ShareState(false, null);
        return Task.FromResult(new ControlResult(true));
    }
}

/// <summary>Dados deste computador, fixos (testes e demonstração).</summary>
public sealed class FixedNetworkInfo(
    string computerName = "SERVIDOR-DEMO", string[]? addresses = null, string windowsVersion = "Windows 10.0.26100 (demonstração)") : INetworkInfo
{
    public string ComputerName { get; } = computerName;
    public IReadOnlyList<string> Addresses { get; } = addresses ?? ["192.168.0.234"];
    public string WindowsVersion { get; } = windowsVersion;
}
