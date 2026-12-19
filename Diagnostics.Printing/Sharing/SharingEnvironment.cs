namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>Como o computador da impressora recebe os outros. É um estado do SERVIDOR: os dois modos não convivem.</summary>
public enum ServerMode { Unknown, NoPassword, Account }

public static class ServerModes
{
    /// <summary>O nome do modo no catálogo, no código de conexão e no relatório.</summary>
    public static string Id(ServerMode mode) => mode switch { ServerMode.NoPassword => "no-password", ServerMode.Account => "account", _ => "unknown" };

    public static ServerMode Parse(string? id) => id switch { "no-password" => ServerMode.NoPassword, "account" => ServerMode.Account, _ => ServerMode.Unknown };
}

/// <summary>Edição e build do Windows: é o que decide se a assinatura SMB é exigida.</summary>
/// <param name="Edition">O EditionID do registro ("Professional", "Core" = Home, "ServerStandard"...). Vazio = não se sabe.</param>
public sealed record WindowsInfo(int Build, string Edition)
{
    private const int Windows11Version24H2 = 26100;

    public bool IsHome => Edition.StartsWith("Core", StringComparison.OrdinalIgnoreCase);
    public bool IsServer => Edition.StartsWith("Server", StringComparison.OrdinalIgnoreCase);

    /// <summary>Exige assinatura ao se conectar a outro (24H2 Pro/Enterprise/Education e Server 2025).</summary>
    public bool RequiresOutboundSigning => Build >= Windows11Version24H2 && !IsHome;

    /// <summary>Exige assinatura de quem chega (24H2 Pro/Enterprise/Education; o Server 2025 não).</summary>
    public bool RequiresInboundSigning => RequiresOutboundSigning && !IsServer;
}

/// <summary>Perguntas sobre o ambiente, todas somente leitura. A versão real fica em Platform.Windows.</summary>
public interface INetworkProbe
{
    /// <summary>O computador está em um domínio (local ou Entra)? null = não consegui saber.</summary>
    bool? IsDomainJoined();
    WindowsInfo Windows();
    /// <summary>Tem bateria: ligar regras em rede pública pesa mais num notebook.</summary>
    bool IsNotebook();
    Task<bool> NameResolvesAsync(string host, CancellationToken cancellationToken);
    /// <summary>A porta aceita conexão em até 3 segundos?</summary>
    Task<bool> PortOpenAsync(string host, int port, CancellationToken cancellationToken);
}

/// <summary>Ambiente falso, para testes e demonstração.</summary>
public sealed class DemoNetworkProbe : INetworkProbe
{
    public bool? Domain { get; set; } = false;
    public WindowsInfo Info { get; set; } = new(26100, "Professional");
    public bool Notebook { get; set; }
    public bool NameWorks { get; set; } = true;
    public bool PortWorks { get; set; } = true;
    /// <summary>Quantas consultas de porta ainda respondem "fechada" antes de voltar ao normal.</summary>
    public int ClosedPortChecks { get; set; }

    public bool? IsDomainJoined() => Domain;
    public WindowsInfo Windows() => Info;
    public bool IsNotebook() => Notebook;
    public Task<bool> NameResolvesAsync(string host, CancellationToken cancellationToken) => Task.FromResult(NameWorks);
    public Task<bool> PortOpenAsync(string host, int port, CancellationToken cancellationToken) =>
        Task.FromResult(ClosedPortChecks-- <= 0 && PortWorks);
}

/// <summary>O que o cliente sabe na hora de classificar um erro.</summary>
/// <param name="ServerApplied">Os passos que o código de conexão diz que o servidor fez; null = sem código.</param>
public sealed record ConnectContext(
    ServerMode Mode, bool? NameResolves, bool? PortOpen, WindowsInfo Client, WindowsInfo? Server, IReadOnlySet<string>? ServerApplied);
