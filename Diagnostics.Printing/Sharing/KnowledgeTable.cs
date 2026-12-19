using System.Text.Json;
using System.Text.Json.Serialization;
using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>Quanto um passo reduz a proteção do computador (ver <c>knowledge.json</c>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StepRisk { Low, Medium, High }

/// <summary>Um comando que a automação sabe dar (ou que só está documentado, quando <see cref="Implemented"/> é false).</summary>
/// <param name="Side">"client", "server" ou "both": em qual computador o passo vale.</param>
/// <param name="Command">O comando equivalente, para o técnico ler. A automação não o executa como texto.</param>
public sealed record SharingStep(
    string Id, string Name, string Side, StepRisk Risk, string Command, StepNote Note, bool Implemented)
{
    /// <summary>Em qual modo do servidor o passo faz sentido: "no-password", "account" ou "both".</summary>
    public required string Mode { get; init; }

    /// <summary>Quando a mudança passa a valer: "immediate", "spooler-restart" ou "server-service-restart".</summary>
    public required string Effect { get; init; }

    /// <summary>
    /// Para onde o "Desfazer" pode levar (nunca o contrário): "off", "absent" (remover o valor/conta), "value:N", "previous"
    /// (o estado de antes) ou "none" (não se desfaz).
    /// </summary>
    public required string SafeDirection { get; init; }

    /// <summary>Passos que o SERVIDOR precisa ter aplicado antes de este valer (dependência entre as duas máquinas).</summary>
    public IReadOnlyList<string> Requires { get; init; } = [];

    /// <summary>"doc" (documentação da Microsoft), "field" (relato de técnicos) ou "seed" (só a nossa experiência).</summary>
    public required string Confidence { get; init; }

    /// <summary>O que, dentro do passo, tem confiança menor que a principal.</summary>
    public string? ConfidenceNote { get; init; }
}

/// <summary>"Quando der este erro, tente estes passos, nesta ordem."</summary>
public sealed record KnowledgeRule(int Error, IReadOnlyList<string> Steps);

/// <summary>Um erro conhecido do compartilhamento, com o que costuma causá-lo e as correções (inclusive as que só o técnico faz).</summary>
public sealed record KnownError(
    int Code, string Name, string Meaning, IReadOnlyList<string> Causes, IReadOnlyList<string> Fixes, string Confidence)
{
    /// <summary>Onde o problema está e onde a correção roda: "client", "server" ou "both".</summary>
    public required string Side { get; init; }

    /// <summary>Quando o lado depende do modo do servidor ("no-password"/"account" → "client"/"server").</summary>
    public IReadOnlyDictionary<string, string> SideByMode { get; init; } = new Dictionary<string, string>();

    /// <summary>De onde vem a informação para classificar: código do Windows, sondagem, código de conexão, edição do cliente.</summary>
    public required IReadOnlyList<string> Sensor { get; init; }

    /// <summary>Os grupos do cliente (K1…K4) que podem corrigir este erro. Vazio = o cliente não aplica nada.</summary>
    public IReadOnlyList<string> ClientGroups { get; init; } = [];

    public string? ConfidenceNote { get; init; }
}

/// <summary>Passos aplicados juntos, com no máximo um reinício no fim (G1…G4 no servidor, K1…K4 no cliente).</summary>
/// <param name="When">Passo do grupo que só entra quando a condição vale (ex.: o cliente exige assinatura SMB).</param>
/// <param name="Always">Preparação que não depende de erro: é conferida e ligada antes da primeira tentativa.</param>
public sealed record StepGroup(
    string Id, string Side, string Mode, IReadOnlyList<string> Steps, IReadOnlyDictionary<string, string> When, bool Always = false);

/// <summary>
/// O catálogo de conhecimento do compartilhamento: os comandos (com descrição e risco), as regras "erro → passos", os dois
/// pacotes e os erros conhecidos. É DADO (<c>knowledge.json</c>, embutido no programa e versionado), não <c>if/else</c>:
/// cada relatório registra a <see cref="Version"/> que decidiu os passos, e a política do cérebro lê daqui.
/// <see cref="Parse"/> valida tudo (um id errado no JSON falha ao carregar, não no meio de um atendimento).
/// </summary>
public sealed class KnowledgeTable
{
    private static readonly string[] Sides = ["client", "server", "both"];
    private static readonly string[] Modes = ["no-password", "account", "both"];
    private static readonly string[] Effects = ["immediate", "spooler-restart", "server-service-restart"];
    private static readonly string[] Confidences = ["doc", "field", "seed"];
    private static readonly string[] Sensors = ["windows-error", "probe", "connection-code", "client-edition"];
    private static readonly string[] Conditions = ["server-requires-inbound-signing", "client-requires-signing"];
    private const string SpoolerRestart = "printing.spooler.restart";
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private readonly Dictionary<int, KnowledgeRule> _rules;

    private KnowledgeTable(
        int version, IReadOnlyDictionary<string, SharingStep> steps, IReadOnlyList<KnowledgeRule> rules,
        IReadOnlyList<string> clientPackage, IReadOnlyList<string> serverPackage, IReadOnlyList<KnownError> errors,
        IReadOnlyList<StepGroup> groups)
    {
        Groups = groups;
        Version = version;
        Steps = steps;
        Rules = rules;
        ClientPackage = clientPackage;
        ServerPackage = serverPackage;
        Errors = errors;
        _rules = rules.ToDictionary(r => r.Error);
    }

    public int Version { get; }
    public IReadOnlyDictionary<string, SharingStep> Steps { get; }
    public IReadOnlyList<KnowledgeRule> Rules { get; }
    public IReadOnlyList<string> ClientPackage { get; }
    public IReadOnlyList<string> ServerPackage { get; }
    public IReadOnlyList<KnownError> Errors { get; }
    /// <summary>Os grupos, na ordem em que são aplicados.</summary>
    public IReadOnlyList<StepGroup> Groups { get; }

    /// <summary>A tabela que vem embutida no programa.</summary>
    public static KnowledgeTable Default => DefaultTable.Value;
    private static readonly Lazy<KnowledgeTable> DefaultTable = new(LoadEmbedded);

    /// <summary>Os passos que a tabela manda tentar para este erro, na ordem. Vazio = erro que a tabela não conhece.</summary>
    public IReadOnlyList<string> StepsFor(int error) => _rules.TryGetValue(error, out var rule) ? rule.Steps : [];

    public KnownError? FindError(int code) => Errors.FirstOrDefault(e => e.Code == code);

    public SharingStep Step(string id) => Steps.TryGetValue(id, out var step)
        ? step
        : throw new KeyNotFoundException($"Passo desconhecido: {id}.");

    private static KnowledgeTable LoadEmbedded()
    {
        using var stream = typeof(KnowledgeTable).Assembly.GetManifestResourceStream("knowledge.json")
            ?? throw new InvalidDataException("O catálogo de conhecimento (knowledge.json) não está embutido no programa.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    private sealed record RawStep(
        string? Name, string? Side, StepRisk Risk, string? Command, string? What, string? Why, string? Lowers, string? Undo, bool Implemented,
        string? Mode, string? Effect, string? SafeDirection, List<string>? Requires, string? Confidence, string? ConfidenceNote);
    private sealed record RawRule(string? Error, List<string>? Steps);
    private sealed record RawError(
        string? Code, string? Name, string? Meaning, List<string>? Causes, List<string>? Fixes, string? Confidence,
        string? Side, Dictionary<string, string>? SideByMode, List<string>? Sensor, List<string>? ClientGroups, string? ConfidenceNote);
    private sealed record RawGroup(string? Id, string? Side, string? Mode, List<string>? Steps, Dictionary<string, string>? When, bool Always);
    private sealed record Raw(
        int Version, Dictionary<string, RawStep>? Steps, List<RawRule>? Rules, List<string>? ClientPackage,
        List<string>? ServerPackage, List<RawError>? Errors, List<RawGroup>? Groups);

    /// <summary>Lê e valida o JSON. Qualquer inconsistência vira <see cref="InvalidDataException"/> com a explicação.</summary>
    public static KnowledgeTable Parse(string json)
    {
        Raw raw;
        try { raw = JsonSerializer.Deserialize<Raw>(json, Options) ?? throw new InvalidDataException("O catálogo está vazio."); }
        catch (JsonException ex) { throw new InvalidDataException($"O catálogo não é um JSON válido: {ex.Message}", ex); }

        if (raw.Version <= 0) throw new InvalidDataException("O catálogo precisa de uma versão maior que zero.");
        if (raw.Steps is not { Count: > 0 }) throw new InvalidDataException("O catálogo não tem passos.");

        var steps = new Dictionary<string, SharingStep>(StringComparer.Ordinal);
        foreach (var (id, s) in raw.Steps)
        {
            foreach (var (field, value) in new[]
                     { ("name", s.Name), ("command", s.Command), ("what", s.What), ("why", s.Why), ("lowers", s.Lowers), ("undo", s.Undo) })
                if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException($"O passo {id} não tem '{field}'.");
            if (!Sides.Contains(s.Side)) throw new InvalidDataException($"O passo {id} tem lado inválido: {s.Side}.");

            var where = $"O passo {id}";
            steps[id] = new SharingStep(id, s.Name!, s.Side!, s.Risk, s.Command!, new StepNote(s.What!, s.Why!, s.Lowers!, s.Undo!, s.Command), s.Implemented)
            {
                Mode = OneOf(s.Mode, Modes, where, "mode"),
                Effect = OneOf(s.Effect, Effects, where, "effect"),
                SafeDirection = IsSafeDirection(s.SafeDirection)
                    ? s.SafeDirection!
                    : throw new InvalidDataException($"{where} tem 'safeDirection' inválido: {s.SafeDirection}."),
                Requires = s.Requires ?? [],
                Confidence = OneOf(s.Confidence, Confidences, where, "confidence"),
                ConfidenceNote = s.ConfidenceNote
            };
        }

        // "requires" aponta para passos que rodam no servidor: só dá para conferir depois que todos foram lidos.
        foreach (var step in steps.Values)
            foreach (var id in step.Requires)
                if (id == step.Id || !steps.TryGetValue(id, out var needed) || needed.Side == "client")
                    throw new InvalidDataException($"O passo {step.Id} exige {id}, que não é um passo do servidor no catálogo.");

        SharingStep Need(string id, string where, params string[] sides)
        {
            if (!steps.TryGetValue(id, out var step)) throw new InvalidDataException($"{where}: o passo {id} não existe.");
            if (!step.Implemented) throw new InvalidDataException($"{where}: o passo {id} ainda não é executado pela automação.");
            if (!sides.Contains(step.Side) && step.Side != "both") throw new InvalidDataException($"{where}: o passo {id} não vale para este lado.");
            return step;
        }

        var rules = new List<KnowledgeRule>();
        foreach (var r in raw.Rules ?? [])
        {
            var code = SharingTimeline.ParseError(r.Error) ?? throw new InvalidDataException($"Regra com erro inválido: {r.Error}.");
            if (rules.Any(x => x.Error == code)) throw new InvalidDataException($"Há duas regras para o erro {r.Error}.");
            if (r.Steps is not { Count: > 0 }) throw new InvalidDataException($"A regra do erro {r.Error} não tem passos.");
            foreach (var id in r.Steps) Need(id, $"Regra {r.Error}", "client");
            rules.Add(new KnowledgeRule(code, r.Steps));
        }

        var client = raw.ClientPackage ?? [];
        foreach (var id in client) Need(id, "Pacote do cliente", "client");
        var server = raw.ServerPackage ?? [];
        foreach (var id in server) Need(id, "Pacote do servidor", "server");

        // Grupos: ainda não exigem "implemented" (os executores dos ids novos vêm nas próximas fases).
        var groups = new List<StepGroup>();
        foreach (var g in raw.Groups ?? [])
        {
            var where = $"O grupo {g.Id}";
            if (string.IsNullOrWhiteSpace(g.Id)) throw new InvalidDataException("Há um grupo sem id.");
            var side = OneOf(g.Side, ["client", "server"], where, "side");
            var mode = OneOf(g.Mode, Modes, where, "mode");
            if (groups.Any(x => x.Id == g.Id && (x.Mode == mode || x.Mode == "both" || mode == "both")))
                throw new InvalidDataException($"{where} aparece duas vezes para o mesmo modo.");
            if (g.Steps is not { Count: > 0 }) throw new InvalidDataException($"{where} não tem passos.");
            foreach (var id in g.Steps)
            {
                if (!steps.TryGetValue(id, out var step)) throw new InvalidDataException($"{where}: o passo {id} não existe.");
                if (id is SpoolerRestart or "printing.server.restart") throw new InvalidDataException($"{where}: o reinício vem do 'effect', não entra na lista.");
                if (step.Side != side && step.Side != "both") throw new InvalidDataException($"{where}: o passo {id} não vale para este lado.");
                if (step.Mode != mode && step.Mode != "both") throw new InvalidDataException($"{where}: o passo {id} não vale neste modo.");
            }
            foreach (var (id, condition) in g.When ?? [])
                if (!g.Steps.Contains(id) || !Conditions.Contains(condition))
                    throw new InvalidDataException($"{where}: condição inválida para {id}: {condition}.");
            groups.Add(new StepGroup(g.Id, side, mode, g.Steps, g.When ?? [], g.Always));
        }

        // Nos grupos do cliente que respondem a erro, nada depende da ordem a não ser o risco: menor primeiro. No servidor a ordem é a das dependências.
        var clientRisks = groups.Where(g => g.Side == "client" && !g.Always).Select(g => g.Steps.Max(id => steps[id].Risk)).ToList();
        if (!clientRisks.SequenceEqual(clientRisks.Order()))
            throw new InvalidDataException("Os grupos do cliente precisam ir do menor para o maior risco.");

        var errors = new List<KnownError>();
        foreach (var e in raw.Errors ?? [])
        {
            var code = SharingTimeline.ParseError(e.Code) ?? throw new InvalidDataException($"Erro conhecido com código inválido: {e.Code}.");
            if (errors.Any(x => x.Code == code)) throw new InvalidDataException($"O erro {e.Code} aparece duas vezes.");
            foreach (var id in e.Fixes ?? [])
                if (!steps.ContainsKey(id)) throw new InvalidDataException($"Erro {e.Code}: a correção {id} não existe.");
            var where = $"O erro {e.Code}";
            foreach (var (mode, side) in e.SideByMode ?? [])
                if (mode is not ("no-password" or "account") || !Sides.Contains(side))
                    throw new InvalidDataException($"{where} tem 'sideByMode' inválido: {mode} → {side}.");
            if (e.Sensor is not { Count: > 0 } || e.Sensor.Any(x => !Sensors.Contains(x)))
                throw new InvalidDataException($"{where} tem 'sensor' inválido ou vazio.");
            foreach (var id in e.ClientGroups ?? [])
                if (!groups.Any(g => g.Id == id && g.Side == "client"))
                    throw new InvalidDataException($"{where}: o grupo {id} não é um grupo do cliente.");

            errors.Add(new KnownError(code, e.Name ?? e.Code!, e.Meaning ?? "", e.Causes ?? [], e.Fixes ?? [],
                OneOf(e.Confidence, Confidences, where, "confidence"))
            {
                Side = OneOf(e.Side, Sides, where, "side"),
                SideByMode = e.SideByMode ?? [],
                Sensor = e.Sensor,
                ClientGroups = e.ClientGroups ?? [],
                ConfidenceNote = e.ConfidenceNote
            });
        }

        return new KnowledgeTable(raw.Version, steps, rules, client, server, errors, groups);
    }

    private static string OneOf(string? value, string[] allowed, string where, string field) =>
        value is not null && allowed.Contains(value)
            ? value
            : throw new InvalidDataException($"{where} tem '{field}' inválido: {value ?? "(vazio)"}.");

    private static bool IsSafeDirection(string? value) =>
        value is "off" or "absent" or "previous" or "none"
        || (value is not null && value.StartsWith("value:", StringComparison.Ordinal) && int.TryParse(value["value:".Length..], out _));
}
