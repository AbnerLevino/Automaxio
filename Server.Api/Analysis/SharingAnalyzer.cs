using AutomationPlatform.Contracts;

namespace AutomationPlatform.Server.Api.Analysis;

/// <summary>
/// Um par "erro → passo": depois de um tentativa que falhou com <see cref="Error"/>, o passo <see cref="StepId"/> foi aplicado
/// <see cref="Tried"/> vezes e a tentativa seguinte conectou em <see cref="Connected"/> delas. Num passo aplicado junto com outros
/// (rodada dirigida) o resultado é do conjunto: é evidência, não prova de qual deles resolveu.
/// </summary>
/// <param name="Error">O código do erro, como "0x0000011B"; null = a tentativa falhou sem código.</param>
public sealed record SharingStepStat(string? Error, string StepId, int Tried, int Connected);

/// <summary>Quantos atendimentos usaram cada versão da tabela de conhecimento e em quantos a impressora conectou: compara versões.</summary>
public sealed record SharingVersionStat(int Version, int Sessions, int Connected);

/// <summary>Qual servidor (pelo NOME; o IP nunca é guardado) atende quais máquinas e quantas vezes a conexão funcionou.</summary>
public sealed record SharingServerStat(string Server, int Sessions, int Connected);

/// <param name="Total">Atendimentos de "conectar a uma impressora compartilhada" no recorte.</param>
/// <param name="Sessions">Os que chegaram a tentar conectar (têm ao menos uma tentativa).</param>
/// <param name="ConnectedFirstTry">Conectaram na primeira tentativa, sem nenhum ajuste.</param>
/// <param name="NeededTargeted">Precisaram do comando do erro (uma ou duas rodadas) e conectaram sem o pacote.</param>
/// <param name="NeededPackage">Chegaram ao pacote completo (conectando ou não).</param>
public sealed record SharingOverview(
    int Total, int Sessions, int Connected, int ConnectedFirstTry, int NeededTargeted, int NeededPackage,
    IReadOnlyList<SharingStepStat> Pairs, IReadOnlyList<SharingVersionStat> Versions, IReadOnlyList<SharingServerStat> Servers);

/// <summary>
/// O primeiro "painel do cérebro": lê as tentativas de conexão que a janela registrou na linha do tempo (o contrato é o
/// <see cref="SharingTimeline"/>) e conta o que mais resolve cada erro. Só calcula; a decisão de mudar a tabela é do autor.
/// </summary>
public static class SharingAnalyzer
{
    public const string ConnectDiagnosticId = "printing.share-connect";

    public static SharingOverview Analyze(IReadOnlyList<JourneyInput> inputs)
    {
        var connects = inputs.Where(i => i.Report.DiagnosticId == ConnectDiagnosticId).ToList();
        var pairs = new Dictionary<(string? Error, string Step), (int Tried, int Connected)>();
        var versions = new Dictionary<int, (int Sessions, int Connected)>();
        var servers = new Dictionary<string, (int Sessions, int Connected)>(StringComparer.OrdinalIgnoreCase);
        int sessions = 0, connected = 0, firstTry = 0, targeted = 0, package = 0;

        foreach (var input in connects)
        {
            var attempts = input.Report.Timeline.Select(SharingTimeline.TryParse).OfType<ConnectAttempt>().OrderBy(a => a.Number).ToList();
            if (attempts.Count == 0) continue;

            sessions++;
            var worked = attempts[^1].Connected;
            if (worked) connected++;
            if (attempts[0].Connected) firstTry++;
            var usedPackage = attempts.Any(a => a.Phase == SharingTimeline.Package);
            if (usedPackage) package++;
            else if (worked && attempts.Any(a => a.Phase == SharingTimeline.Targeted)) targeted++;

            for (var i = 0; i + 1 < attempts.Count; i++)
            {
                var error = attempts[i].ErrorCode is { } code ? SharingTimeline.FormatError(code) : null;
                var next = attempts[i + 1];
                foreach (var step in next.Applied)
                {
                    var key = (error, step);
                    var (tried, ok) = pairs.GetValueOrDefault(key);
                    pairs[key] = (tried + 1, ok + (next.Connected ? 1 : 0));
                }
            }

            var version = attempts[0].TableVersion;
            var (vs, vc) = versions.GetValueOrDefault(version);
            versions[version] = (vs + 1, vc + (worked ? 1 : 0));

            // O nome do servidor só existe quando a pessoa digitou um nome (por IP, o relatório não guarda nada).
            if (input.Report.Timeline.FirstOrDefault(e => e.Data is { } d && d.GetValueOrDefault("type") == "connect-context")?.Data?.GetValueOrDefault("server") is { Length: > 0 } server)
            {
                var (ss, sc) = servers.GetValueOrDefault(server);
                servers[server] = (ss + 1, sc + (worked ? 1 : 0));
            }
        }

        return new SharingOverview(
            connects.Count, sessions, connected, firstTry, targeted, package,
            pairs.Select(p => new SharingStepStat(p.Key.Error, p.Key.Step, p.Value.Tried, p.Value.Connected))
                .OrderBy(p => p.Error ?? "~", StringComparer.Ordinal).ThenByDescending(p => p.Tried).ThenBy(p => p.StepId, StringComparer.Ordinal).ToList(),
            versions.OrderBy(v => v.Key).Select(v => new SharingVersionStat(v.Key, v.Value.Sessions, v.Value.Connected)).ToList(),
            servers.OrderByDescending(s => s.Value.Sessions).ThenBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
                .Select(s => new SharingServerStat(s.Key, s.Value.Sessions, s.Value.Connected)).ToList());
    }
}
