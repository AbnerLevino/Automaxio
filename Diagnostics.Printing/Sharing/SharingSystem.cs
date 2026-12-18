using System.Security.Cryptography;
using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>
/// Tudo que os passos do compartilhamento tocam no Windows, numa interface só: registro, conta Convidado, contas locais,
/// credenciais e o serviço de impressão. A implementação real fica em Platform.Windows; os testes e a demonstração usam
/// <see cref="InMemorySharingSystem"/>. Chaves de registro vêm completas ("HKLM\...").
/// </summary>
public interface ISharingSystem
{
    int? GetDword(string key, string name);
    void SetDword(string key, string name, int value);
    void DeleteValue(string key, string name);

    /// <summary>A conta Convidado está ativa? null = o Windows não a encontrou.</summary>
    bool? IsGuestEnabled();
    void SetGuestEnabled(bool enabled);

    bool UserExists(string name);
    /// <summary>Cria uma conta local COMUM (sem administrador).</summary>
    void CreateUser(string name, string password);
    void DeleteUser(string name);

    void WriteCredential(string target, string userName, string password);
    void DeleteCredential(string target);

    Task<bool> RestartSpoolerAsync(CancellationToken cancellationToken);

    /// <summary>Em quais tipos de rede um grupo de regras do firewall está ligado: soma de 1 (domínio), 2 (privada) e 4 (pública).</summary>
    int GetFirewallGroupProfiles(string group);
    void SetFirewallGroupProfiles(string group, int enabledProfiles);

    /// <summary>Tipo de inicialização de um serviço: 2 = automático, 3 = manual, 4 = desativado; null = o Windows não o encontrou.</summary>
    int? GetServiceStartMode(string service);
    void SetServiceStartMode(string service, int mode);

    /// <summary>Liga o serviço (se já estiver rodando, não faz nada).</summary>
    void StartService(string service);
}

/// <summary>Uma mudança que a automação fez e que dá para desfazer: o valor de antes fica guardado.</summary>
/// <param name="Kind">"dword" (registro), "guest", "user" ou "credential".</param>
/// <param name="Previous">dword: o valor de antes (null = não existia); guest: 1 = estava ativa, 0 = estava desativada.</param>
public sealed record JournalEntry(
    string StepId, string Kind, string? Key, string? Name, int? Previous, string? Target, DateTimeOffset AtUtc);

/// <summary>O diário das mudanças. Persistente na versão real (para o "Restaurar proteções" funcionar depois de fechar o programa).</summary>
public interface IUndoJournal
{
    IReadOnlyList<JournalEntry> Entries { get; }
    void Add(JournalEntry entry);
    void Replace(IReadOnlyList<JournalEntry> entries);
}

public sealed class InMemoryUndoJournal : IUndoJournal
{
    private readonly List<JournalEntry> _entries = [];
    public IReadOnlyList<JournalEntry> Entries { get { lock (_entries) return [.. _entries]; } }
    public void Add(JournalEntry entry) { lock (_entries) _entries.Add(entry); }
    public void Replace(IReadOnlyList<JournalEntry> entries) { lock (_entries) { _entries.Clear(); _entries.AddRange(entries); } }
}

/// <summary>Uma credencial que a pessoa digitou. A senha nunca é registrada.</summary>
public sealed record SharingCredential(string UserName, string Password);

/// <summary>
/// Aplica os passos do catálogo, pelo id, e guarda o valor anterior de cada mudança no diário. Cada passo LÊ de novo o que
/// mudou antes de dizer que aplicou. Só executa ids do catálogo marcados como implementados; nunca texto livre.
/// </summary>
/// <param name="server">O servidor da conexão (para guardar a credencial); null no servidor.</param>
/// <param name="credentials">Pede usuário e senha à pessoa, só quando o passo da credencial chega. Null = a pessoa cancelou.</param>
public sealed class SharingStepRunner(
    ISharingSystem system, IUndoJournal journal, KnowledgeTable table, TimeProvider? clock = null,
    string? server = null, Func<CancellationToken, Task<SharingCredential?>>? credentials = null) : ISharingStepRunner
{
    /// <summary>O nome da conta comum que o servidor cria. Fixo e conhecido: o cartão do servidor o mostra ao técnico.</summary>
    public const string SupportAccountName = "automaxion-print";

    private const string LanmanKey = @"HKLM\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters";
    private const string PrintKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Print";
    private const string RpcPolicyKey = @"HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC";
    private const string PointAndPrintKey = @"HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\PointAndPrint";
    private const string LsaKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Lsa";

    /// <summary>Os grupos de regras do firewall pelo identificador do Windows (não muda com o idioma): Descoberta de Rede e Compartilhamento de Arquivo e Impressora.</summary>
    public const string NetworkDiscoveryGroup = "@FirewallAPI.dll,-32752";
    public const string FileAndPrinterSharingGroup = "@FirewallAPI.dll,-28502";

    /// <summary>Domínio (1) + privada (2) + pública (4): "em todos os tipos de rede".</summary>
    public const int AllProfiles = 7;
    private const int Automatic = 2;

    private static readonly string[] DiscoveryServices = ["FDResPub", "SSDPSRV", "upnphost", "fdPHost"];
    private static readonly string[] SharingServices = ["LanmanServer"];

    public static bool IsKnownFirewallGroup(string? group) => group is NetworkDiscoveryGroup or FileAndPrinterSharingGroup;

    public static bool IsKnownService(string? service) =>
        DiscoveryServices.Concat(SharingServices).Contains(service, StringComparer.OrdinalIgnoreCase);

    /// <summary>Os passos que são "gravar um número no registro". Confirmar cada chave no ensaio real é pendência do desenho.</summary>
    private static readonly Dictionary<string, (string Key, string Name, int Value)> RegistrySteps = new(StringComparer.Ordinal)
    {
        ["printing.share.insecure-guest-on"] = (LanmanKey, "AllowInsecureGuestAuth", 1),
        ["printing.share.smb-signing-off"] = (LanmanKey, "RequireSecuritySignature", 0),
        ["printing.share.rpc-privacy-off"] = (PrintKey, "RpcAuthnLevelPrivacyEnabled", 0),
        ["printing.share.rpc-named-pipe"] = (RpcPolicyKey, "RpcUseNamedPipeProtocol", 1),
        ["printing.share.rpc-protocols"] = (RpcPolicyKey, "RpcProtocols", 7),
        ["printing.share.point-and-print-off"] = (PointAndPrintKey, "RestrictDriverInstallationToAdministrators", 0),
        // Equivale a "Desativar compartilhamento protegido por senha": o acesso pela rede passa a ser como Convidado. A confirmar no ensaio real.
        ["printing.share.password-protection-off"] = (LsaKey, "forceguest", 1)
    };

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>
    /// Este valor do registro é um dos que os passos mudam? A restauração roda como administrador e lê o diário de um arquivo:
    /// só pode gravar onde um passo conhecido grava, senão um arquivo adulterado viraria escrita em qualquer chave.
    /// </summary>
    public static bool IsKnownRegistryValue(string? key, string? name) =>
        RegistrySteps.Values.Any(v => string.Equals(v.Key, key, StringComparison.OrdinalIgnoreCase) && string.Equals(v.Name, name, StringComparison.Ordinal));

    public async Task<StepResult> ApplyAsync(string stepId, CancellationToken cancellationToken)
    {
        if (!table.Steps.TryGetValue(stepId, out var step) || !step.Implemented)
            return new StepResult(false, "esse passo não existe ou ainda não é executado pela automação.");

        try
        {
            if (RegistrySteps.TryGetValue(stepId, out var registry)) return SetRegistry(stepId, registry.Key, registry.Name, registry.Value);
            return stepId switch
            {
                "printing.spooler.restart" => await RestartSpoolerAsync(),
                "printing.share.guest-account-on" => EnableGuest(stepId),
                "printing.share.support-account" => CreateSupportAccount(stepId),
                "printing.share.credential-save" => await SaveCredentialAsync(stepId, cancellationToken),
                "printing.share.network-discovery-all" => EnableFirewallGroup(stepId, NetworkDiscoveryGroup, DiscoveryServices),
                "printing.share.file-printer-sharing-all" => EnableFirewallGroup(stepId, FileAndPrinterSharingGroup, SharingServices),
                _ => new StepResult(false, "esse passo não tem executor.")
            };
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            return new StepResult(false, $"o Windows não permitiu: {ex.Message}");
        }
    }

    /// <summary>
    /// Anota a mudança no diário ANTES de fazê-la (se o programa cair no meio, a anotação já existe), mas tira a anotação se o Windows
    /// recusar: uma mudança que não aconteceu não pode constar como feita, senão "Restaurar proteções" desfaria algo que nunca mudou.
    /// </summary>
    private void Change(JournalEntry entry, Action apply)
    {
        journal.Add(entry);
        try { apply(); }
        catch
        {
            var all = journal.Entries.ToList();
            var at = all.FindLastIndex(e => e == entry);
            if (at >= 0) { all.RemoveAt(at); journal.Replace(all); }
            throw;
        }
    }

    private StepResult SetRegistry(string stepId, string key, string name, int value)
    {
        var before = system.GetDword(key, name);
        if (before == value) return new StepResult(true, "já estava assim.");

        Change(new JournalEntry(stepId, "dword", key, name, before, null, _clock.GetUtcNow()), () => system.SetDword(key, name, value));
        return system.GetDword(key, name) == value
            ? new StepResult(true, "ajuste feito e conferido.")
            : new StepResult(false, "gravei, mas ao ler de novo o valor não é o esperado.");
    }

    private StepResult EnableGuest(string stepId)
    {
        switch (system.IsGuestEnabled())
        {
            case null: return new StepResult(false, "não encontrei a conta Convidado neste computador.");
            case true: return new StepResult(true, "a conta Convidado já estava ativa.");
        }

        Change(new JournalEntry(stepId, "guest", null, null, 0, null, _clock.GetUtcNow()), () => system.SetGuestEnabled(true));
        return system.IsGuestEnabled() == true
            ? new StepResult(true, "conta Convidado ativada e conferida.")
            : new StepResult(false, "tentei ativar, mas a conta continua desativada.");
    }

    private StepResult CreateSupportAccount(string stepId)
    {
        if (system.UserExists(SupportAccountName))
            return new StepResult(false, $"a conta {SupportAccountName} já existe; use a senha que foi mostrada quando ela foi criada.");

        var password = PasswordGenerator.Create();
        Change(new JournalEntry(stepId, "user", null, SupportAccountName, null, null, _clock.GetUtcNow()), () => system.CreateUser(SupportAccountName, password));
        return system.UserExists(SupportAccountName)
            ? new StepResult(true, $"conta comum {SupportAccountName} criada.", Secret: password)
            : new StepResult(false, "tentei criar a conta, mas ela não aparece.");
    }

    private async Task<StepResult> SaveCredentialAsync(string stepId, CancellationToken ct)
    {
        if (server is null || credentials is null) return new StepResult(false, "não há servidor ou credencial para guardar.");
        if (await credentials(ct) is not { } credential) return new StepResult(false, "a pessoa não informou a conta, então não guardei credencial.");

        Change(new JournalEntry(stepId, "credential", null, null, null, server, _clock.GetUtcNow()),
            () => system.WriteCredential(server, $@"{server}\{credential.UserName}", credential.Password));
        return new StepResult(true, "credencial guardada no Windows.");
    }

    /// <summary>
    /// Liga um grupo de regras do firewall em TODOS os tipos de rede e garante que os serviços dele estejam automáticos e ligados.
    /// O estado de antes (por tipo de rede) vai para o diário; no fim, LÊ de novo e só diz que aplicou se as três redes ficaram ligadas.
    /// </summary>
    private StepResult EnableFirewallGroup(string stepId, string group, string[] services)
    {
        foreach (var service in services)
        {
            if (system.GetServiceStartMode(service) is not { } mode) continue;   // um serviço que este Windows não tem não impede o resto
            if (mode != Automatic)
            {
                Change(new JournalEntry(stepId, "service", null, service, mode, null, _clock.GetUtcNow()), () => system.SetServiceStartMode(service, Automatic));
            }
            system.StartService(service);
        }

        var before = system.GetFirewallGroupProfiles(group);
        if (before != AllProfiles)
        {
            Change(new JournalEntry(stepId, "firewall", null, group, before, null, _clock.GetUtcNow()), () => system.SetFirewallGroupProfiles(group, AllProfiles));
        }

        return system.GetFirewallGroupProfiles(group) == AllProfiles
            ? new StepResult(true, before == AllProfiles ? "já estava ligado em todos os tipos de rede." : "ligado em todos os tipos de rede e conferido.")
            : new StepResult(false, "configurei, mas ao ler de novo o firewall não mostra o grupo ligado nas três redes.");
    }

    private async Task<StepResult> RestartSpoolerAsync() =>
        await system.RestartSpoolerAsync(CancellationToken.None)
            ? new StepResult(true, "serviço de impressão reiniciado.")
            : new StepResult(false, "não consegui reiniciar o serviço de impressão.");
}

/// <summary>Desfaz, na ordem inversa, o que o diário guardou. O que não deu para desfazer continua no diário.</summary>
public static class SharingRestorer
{
    public sealed record Result(int Restored, IReadOnlyList<string> Failures);

    public static async Task<Result> RestoreAsync(IUndoJournal journal, ISharingSystem system, KnowledgeTable table, CancellationToken ct)
    {
        var kept = new List<JournalEntry>();
        var failures = new List<string>();
        var restored = 0;

        foreach (var entry in journal.Entries.Reverse())
        {
            if (!IsKnown(entry))
            {
                failures.Add($"entrada desconhecida no diário ({entry.StepId}): ignorei e descartei, por segurança.");
                continue;
            }

            try
            {
                switch (entry.Kind)
                {
                    case "dword" when entry.Previous is { } before: system.SetDword(entry.Key!, entry.Name!, before); break;
                    case "dword": system.DeleteValue(entry.Key!, entry.Name!); break;
                    case "guest": system.SetGuestEnabled(entry.Previous == 1); break;
                    case "user": if (system.UserExists(entry.Name!)) system.DeleteUser(entry.Name!); break;
                    case "credential": system.DeleteCredential(entry.Target!); break;
                    case "firewall": system.SetFirewallGroupProfiles(entry.Name!, entry.Previous ?? 0); break;
                    case "service": system.SetServiceStartMode(entry.Name!, entry.Previous ?? 3); break;
                }
                restored++;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
            {
                kept.Add(entry);
                failures.Add($"{Name(table, entry.StepId)}: {ex.Message}");
            }
        }

        journal.Replace([.. kept.AsEnumerable().Reverse()]);
        if (restored > 0) await system.RestartSpoolerAsync(ct);   // as chaves de impressão só valem de novo depois disso
        return new Result(restored, failures);
    }

    private static bool IsKnown(JournalEntry entry) => entry.Kind switch
    {
        "dword" => SharingStepRunner.IsKnownRegistryValue(entry.Key, entry.Name),
        "guest" => true,
        "user" => string.Equals(entry.Name, SharingStepRunner.SupportAccountName, StringComparison.OrdinalIgnoreCase),
        "credential" => !string.IsNullOrWhiteSpace(entry.Target),
        "firewall" => SharingStepRunner.IsKnownFirewallGroup(entry.Name) && entry.Previous is >= 0 and <= SharingStepRunner.AllProfiles,
        "service" => SharingStepRunner.IsKnownService(entry.Name) && entry.Previous is 2 or 3 or 4,
        _ => false
    };

    public static string Name(KnowledgeTable table, string stepId) => table.Steps.TryGetValue(stepId, out var s) ? s.Name : stepId;
}

/// <summary>Gera a senha da conta de compartilhamento: 16 caracteres, com maiúscula, minúscula, número e símbolo, sem letras que se confundem.</summary>
public static class PasswordGenerator
{
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";
    private const string Digits = "23456789";
    private const string Symbols = "#$%&*+-=?@";

    public static string Create(int length = 16)
    {
        var all = Upper + Lower + Digits + Symbols;
        var chars = new List<char> { Pick(Upper), Pick(Lower), Pick(Digits), Pick(Symbols) };
        while (chars.Count < length) chars.Add(Pick(all));
        for (var i = chars.Count - 1; i > 0; i--)   // embaralha (Fisher-Yates) com aleatório criptográfico
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string([.. chars]);
    }

    private static char Pick(string alphabet) => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
}
