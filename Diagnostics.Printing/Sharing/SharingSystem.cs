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
    /// <summary>Troca a senha de uma conta local que já existe.</summary>
    void SetUserPassword(string name, string password);

    /// <summary>Fecha as conexões que este computador tem abertas com o servidor. Devolve quantas fechou.</summary>
    int ClearConnections(string server);

    /// <summary>Reinicia o serviço Servidor (compartilhamento). Derruba as conexões abertas com este computador.</summary>
    Task<bool> RestartServerServiceAsync(CancellationToken cancellationToken);
    bool IsSpoolerRunning();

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

/// <summary>
/// Uma linha do histórico: uma mudança que a automação fez, com o antes e o depois. A linha nunca é apagada: quando desfeita (ou
/// recusada) ela só muda de situação.
/// </summary>
/// <param name="Kind">"dword" (registro), "guest", "user", "credential", "firewall", "service" ou "share".</param>
/// <param name="Previous">dword: o valor de antes (null = não existia); guest: 1 = estava ativa, 0 = estava desativada.</param>
public sealed record JournalEntry(
    string StepId, string Kind, string? Key, string? Name, int? Previous, string? Target, DateTimeOffset AtUtc)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>O valor que ficou depois da mudança (o "depois" do histórico). Null quando não é um número.</summary>
    public int? Applied { get; init; }
    public DateTimeOffset? UndoneAtUtc { get; init; }
    /// <summary>Preenchido quando o programa se recusou a desfazer esta linha.</summary>
    public string? Refusal { get; init; }
    public bool IsActive => UndoneAtUtc is null && Refusal is null;
}

/// <summary>O histórico das mudanças. Persistente na versão real (para o "Restaurar proteções" funcionar depois de fechar o programa).</summary>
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
    private const string LanmanServerKey = @"HKLM\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters";

    /// <summary>Os grupos de regras do firewall pelo identificador do Windows (não muda com o idioma): Descoberta de Rede e Compartilhamento de Arquivo e Impressora.</summary>
    public const string NetworkDiscoveryGroup = "@FirewallAPI.dll,-32752";
    public const string FileAndPrinterSharingGroup = "@FirewallAPI.dll,-28502";

    /// <summary>Domínio (1) + privada (2) + pública (4): "em todos os tipos de rede".</summary>
    public const int AllProfiles = 7;
    private const int Automatic = 2;

    private static readonly string[] DiscoveryServices = ["FDResPub", "SSDPSRV", "upnphost", "fdPHost"];
    private static readonly string[] SharingServices = ["LanmanServer"];

    /// <summary>O valor de registro que um passo grava, ou null se o passo não é desse tipo.</summary>
    public static (string Key, string Name)? RegistryValueOf(string stepId) =>
        RegistrySteps.TryGetValue(stepId, out var v) ? (v.Key, v.Name) : null;

    /// <summary>Este passo mexe neste grupo do firewall / neste serviço?</summary>
    public static bool StepTouches(string stepId, string? groupOrService) => stepId switch
    {
        "printing.share.network-discovery-all" => groupOrService == NetworkDiscoveryGroup || DiscoveryServices.Contains(groupOrService, StringComparer.OrdinalIgnoreCase),
        "printing.share.file-printer-sharing-all" => groupOrService == FileAndPrinterSharingGroup || SharingServices.Contains(groupOrService, StringComparer.OrdinalIgnoreCase),
        _ => false
    };

    /// <summary>A ativação de rede deste passo já está feita (todos os perfis e serviços automáticos)? Só leitura.</summary>
    public static bool IsNetworkStepActive(ISharingSystem system, string stepId)
    {
        var (group, services) = stepId == "printing.share.network-discovery-all"
            ? (NetworkDiscoveryGroup, DiscoveryServices)
            : (FileAndPrinterSharingGroup, SharingServices);
        return system.GetFirewallGroupProfiles(group) == AllProfiles
            && services.All(s => system.GetServiceStartMode(s) is null or Automatic);
    }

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
        ["printing.share.password-protection-off"] = (LsaKey, "forceguest", 1),
        ["printing.share.password-protection-on"] = (LsaKey, "forceguest", 0),
        ["printing.share.server-smb-signing-off"] = (LanmanServerKey, "RequireSecuritySignature", 0)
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
                "printing.server.restart" => await system.RestartServerServiceAsync(CancellationToken.None)
                    ? new StepResult(true, "serviço Servidor reiniciado.")
                    : new StepResult(false, "não consegui reiniciar o serviço Servidor."),
                "printing.share.guest-account-on" => EnableGuest(stepId),
                "printing.share.support-account" => CreateSupportAccount(stepId),
                "printing.share.clear-connections" => ClearConnections(),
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
        var was = before?.ToString() ?? "(não existia)";
        if (before == value) return new StepResult(true, "já estava assim.", Changed: false) { Before = was, After = was };

        Change(new JournalEntry(stepId, "dword", key, name, before, null, _clock.GetUtcNow()) { Applied = value }, () => system.SetDword(key, name, value));
        return system.GetDword(key, name) == value
            ? new StepResult(true, "ajuste feito e conferido.") { Before = was, After = value.ToString() }
            : new StepResult(false, "gravei, mas ao ler de novo o valor não é o esperado.");
    }

    private StepResult EnableGuest(string stepId)
    {
        switch (system.IsGuestEnabled())
        {
            case null: return new StepResult(false, "não encontrei a conta Convidado neste computador.");
            case true: return new StepResult(true, "a conta Convidado já estava ativa.", Changed: false) { Before = "ativa", After = "ativa" };
        }

        Change(new JournalEntry(stepId, "guest", null, null, 0, null, _clock.GetUtcNow()) { Applied = 1 }, () => system.SetGuestEnabled(true));
        return system.IsGuestEnabled() == true
            ? new StepResult(true, "conta Convidado ativada e conferida.") { Before = "desativada", After = "ativa" }
            : new StepResult(false, "tentei ativar, mas a conta continua desativada.");
    }

    private StepResult CreateSupportAccount(string stepId)
    {
        var password = PasswordGenerator.Create();
        if (system.UserExists(SupportAccountName))
        {
            // Redefinir a senha não é "criar a conta": não entra no histórico, senão o desfazer apagaria uma conta que já existia.
            system.SetUserPassword(SupportAccountName, password);
            return new StepResult(true, $"a conta {SupportAccountName} já existia: gerei uma senha nova.", Secret: password);
        }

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

    // Fechar conexões não se desfaz (o catálogo marca "none"), então não vira linha do histórico.
    private StepResult ClearConnections()
    {
        if (server is null) return new StepResult(false, "não há servidor para limpar conexões.");
        var closed = system.ClearConnections(server);
        return new StepResult(true, closed == 0 ? "não havia conexões antigas." : $"fechei {closed} conexão(ões) antiga(s).", Changed: closed > 0);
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
                Change(new JournalEntry(stepId, "service", null, service, mode, null, _clock.GetUtcNow()) { Applied = Automatic }, () => system.SetServiceStartMode(service, Automatic));
            }
            system.StartService(service);
        }

        var changed = services.Any(s => journal.Entries.Any(e => e.IsActive && e.StepId == stepId && e.Name == s));
        var before = system.GetFirewallGroupProfiles(group);
        if (before != AllProfiles)
        {
            Change(new JournalEntry(stepId, "firewall", null, group, before, null, _clock.GetUtcNow()) { Applied = AllProfiles }, () => system.SetFirewallGroupProfiles(group, AllProfiles));
        }

        return system.GetFirewallGroupProfiles(group) == AllProfiles
            ? new StepResult(true, before == AllProfiles ? "já estava ligado em todos os tipos de rede." : "ligado em todos os tipos de rede e conferido.",
                Changed: changed || before != AllProfiles) { Before = SharingHistory.Profiles(before), After = SharingHistory.Profiles(AllProfiles) }
            : new StepResult(false, "configurei, mas ao ler de novo o firewall não mostra o grupo ligado nas três redes.");
    }

    private async Task<StepResult> RestartSpoolerAsync() =>
        await system.RestartSpoolerAsync(CancellationToken.None)
            ? new StepResult(true, "serviço de impressão reiniciado.")
            : new StepResult(false, "não consegui reiniciar o serviço de impressão.");
}

/// <summary>
/// Desfaz, na ordem inversa, as linhas ativas do histórico (ou só uma). DESFAZER NUNCA REDUZ A PROTEÇÃO: o arquivo do histórico
/// pode ser editado, e a restauração roda como administrador, então cada linha é conferida contra o catálogo e contra o estado
/// atual do computador. O que não deu para desfazer continua ativo; o que foi recusado fica registrado com o motivo.
/// </summary>
public static class SharingRestorer
{
    public sealed record Result(int Restored, IReadOnlyList<string> Failures);

    private const string Unknown = "entrada desconhecida no histórico: ignorei, por segurança.";
    private const string Unsafe = "desfazer reduziria a proteção deste computador: recusei.";

    public static async Task<Result> RestoreAsync(
        IUndoJournal journal, ISharingSystem system, KnowledgeTable table, CancellationToken ct,
        IPrinterSharing? sharing = null, Guid? only = null)
    {
        var lines = journal.Entries.ToList();
        var failures = new List<string>();
        var restored = 0;
        var restartSpooler = false;

        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var entry = lines[i];
            if (!entry.IsActive || (only is not null && entry.Id != only) || !CanUndo(table, entry)) continue;

            try
            {
                var refusal = await UndoAsync(entry, system, table, sharing, ct);
                if (refusal is null)
                {
                    lines[i] = entry with { UndoneAtUtc = DateTimeOffset.UtcNow };
                    restored++;
                    restartSpooler |= table.Steps[entry.StepId].Effect == "spooler-restart";
                }
                else
                {
                    lines[i] = entry with { Refusal = refusal };
                    failures.Add($"{Name(table, entry.StepId)}: {refusal}");
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
            {
                failures.Add($"{Name(table, entry.StepId)}: {ex.Message}");   // continua ativa: dá para tentar de novo
            }
        }

        journal.Replace(lines);
        if (restartSpooler) await system.RestartSpoolerAsync(ct);   // as chaves de impressão só valem de novo depois disso
        return new Result(restored, failures);
    }

    /// <summary>
    /// Há linhas que ficam no histórico mas não se desfazem (ligar a proteção por senha): não são falha de restauração.
    /// </summary>
    public static bool CanUndo(KnowledgeTable table, JournalEntry entry) =>
        !table.Steps.TryGetValue(entry.StepId, out var step) || step.SafeDirection != "none";

    /// <returns>null = desfeito; texto = por que me recusei.</returns>
    private static async Task<string?> UndoAsync(
        JournalEntry entry, ISharingSystem system, KnowledgeTable table, IPrinterSharing? sharing, CancellationToken ct)
    {
        if (!table.Steps.TryGetValue(entry.StepId, out var step)) return Unknown;

        switch (entry.Kind)
        {
            case "dword":
            {
                if (SharingStepRunner.RegistryValueOf(entry.StepId) is not { } value
                    || !string.Equals(value.Key, entry.Key, StringComparison.OrdinalIgnoreCase) || value.Name != entry.Name) return Unknown;

                // "absent" = o seguro é o padrão do Windows. "value:N" = só volta a N (ou ao padrão, se o valor não existia).
                if (step.SafeDirection == "absent" || entry.Previous is null) { system.DeleteValue(value.Key, value.Name); return null; }
                if (step.SafeDirection != $"value:{entry.Previous}") return Unsafe;
                system.SetDword(value.Key, value.Name, entry.Previous.Value);
                return null;
            }
            case "guest":
                if (entry.StepId != "printing.share.guest-account-on") return Unknown;
                if (entry.Previous != 0) return Unsafe;
                system.SetGuestEnabled(false);
                return null;
            case "user":
                if (entry.StepId != "printing.share.support-account"
                    || !string.Equals(entry.Name, SharingStepRunner.SupportAccountName, StringComparison.OrdinalIgnoreCase)) return Unknown;
                if (system.UserExists(SharingStepRunner.SupportAccountName)) system.DeleteUser(SharingStepRunner.SupportAccountName);
                return null;
            case "credential":
                if (entry.StepId != "printing.share.credential-save" || string.IsNullOrWhiteSpace(entry.Target)) return Unknown;
                system.DeleteCredential(entry.Target);
                return null;
            case "firewall":
                if (!SharingStepRunner.IsKnownFirewallGroup(entry.Name) || !SharingStepRunner.StepTouches(entry.StepId, entry.Name)
                    || entry.Previous is not (>= 0 and <= SharingStepRunner.AllProfiles)) return Unknown;
                // Só pode DESLIGAR tipos de rede em relação a agora, nunca ligar.
                if ((entry.Previous.Value & ~system.GetFirewallGroupProfiles(entry.Name!)) != 0) return Unsafe;
                system.SetFirewallGroupProfiles(entry.Name!, entry.Previous.Value);
                return null;
            case "service":
                if (!SharingStepRunner.IsKnownService(entry.Name) || !SharingStepRunner.StepTouches(entry.StepId, entry.Name)
                    || entry.Previous is not (2 or 3 or 4)) return Unknown;
                // 2 = automático, 3 = manual, 4 = desativado: número menor expõe mais.
                if (system.GetServiceStartMode(entry.Name!) is { } now && entry.Previous < now) return Unsafe;
                system.SetServiceStartMode(entry.Name!, entry.Previous.Value);
                return null;
            case "share":
                if (entry.StepId != "printing.share.enable" || string.IsNullOrWhiteSpace(entry.Name)) return Unknown;
                if (sharing is null) throw new InvalidOperationException("não há como desligar o compartilhamento aqui.");
                var result = await sharing.DisableAsync(entry.Name, ct);
                if (!result.Succeeded) throw new InvalidOperationException(result.Detail ?? "o Windows não permitiu.");
                return null;
            default:
                return Unknown;
        }
    }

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
