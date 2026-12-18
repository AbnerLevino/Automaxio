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
    string Id, string Name, string Side, StepRisk Risk, string Command, StepNote Note, bool Implemented);

/// <summary>"Quando der este erro, tente estes passos, nesta ordem."</summary>
public sealed record KnowledgeRule(int Error, IReadOnlyList<string> Steps);

/// <summary>Um erro conhecido do compartilhamento, com o que costuma causá-lo e as correções (inclusive as que só o técnico faz).</summary>
public sealed record KnownError(
    int Code, string Name, string Meaning, IReadOnlyList<string> Causes, IReadOnlyList<string> Fixes, string Confidence);

/// <summary>
/// O catálogo de conhecimento do compartilhamento: os comandos (com descrição e risco), as regras "erro → passos", os dois
/// pacotes e os erros conhecidos. É DADO (<c>knowledge.json</c>, embutido no programa e versionado), não <c>if/else</c>:
/// cada relatório registra a <see cref="Version"/> que decidiu os passos, e a política do cérebro lê daqui.
/// <see cref="Parse"/> valida tudo (um id errado no JSON falha ao carregar, não no meio de um atendimento).
/// </summary>
public sealed class KnowledgeTable
{
    private static readonly string[] Sides = ["client", "server", "both"];
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private readonly Dictionary<int, KnowledgeRule> _rules;

    private KnowledgeTable(
        int version, IReadOnlyDictionary<string, SharingStep> steps, IReadOnlyList<KnowledgeRule> rules,
        IReadOnlyList<string> clientPackage, IReadOnlyList<string> serverPackage, IReadOnlyList<KnownError> errors)
    {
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
        string? Name, string? Side, StepRisk Risk, string? Command, string? What, string? Why, string? Lowers, string? Undo, bool Implemented);
    private sealed record RawRule(string? Error, List<string>? Steps);
    private sealed record RawError(
        string? Code, string? Name, string? Meaning, List<string>? Causes, List<string>? Fixes, string? Confidence);
    private sealed record Raw(
        int Version, Dictionary<string, RawStep>? Steps, List<RawRule>? Rules, List<string>? ClientPackage,
        List<string>? ServerPackage, List<RawError>? Errors);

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

            steps[id] = new SharingStep(id, s.Name!, s.Side!, s.Risk, s.Command!, new StepNote(s.What!, s.Why!, s.Lowers!, s.Undo!, s.Command), s.Implemented);
        }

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

        var errors = new List<KnownError>();
        foreach (var e in raw.Errors ?? [])
        {
            var code = SharingTimeline.ParseError(e.Code) ?? throw new InvalidDataException($"Erro conhecido com código inválido: {e.Code}.");
            if (errors.Any(x => x.Code == code)) throw new InvalidDataException($"O erro {e.Code} aparece duas vezes.");
            foreach (var id in e.Fixes ?? [])
                if (!steps.ContainsKey(id)) throw new InvalidDataException($"Erro {e.Code}: a correção {id} não existe.");
            errors.Add(new KnownError(code, e.Name ?? e.Code!, e.Meaning ?? "", e.Causes ?? [], e.Fixes ?? [], e.Confidence ?? "seed"));
        }

        return new KnowledgeTable(raw.Version, steps, rules, client, server, errors);
    }
}
