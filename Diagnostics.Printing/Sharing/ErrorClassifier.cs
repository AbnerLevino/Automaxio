namespace AutomationPlatform.Diagnostics.Printing.Sharing;

public enum ErrorSide { Unknown, Client, Server }

/// <param name="Groups">Os grupos do cliente que podem corrigir (só quando o lado é o cliente; vazio = só à mão).</param>
public sealed record Classification(ErrorSide Side, IReadOnlyList<string> Groups)
{
    public static Classification Server { get; } = new(ErrorSide.Server, []);
    public static Classification Unknown { get; } = new(ErrorSide.Unknown, []);
}

/// <summary>
/// De que lado está o erro, considerando o modo do servidor, a sondagem e o que o servidor já fez. Na dúvida, o servidor vem
/// primeiro: orientar não muda nada em computador nenhum.
/// </summary>
public static class ErrorClassifier
{
    private const int PathNotFound = 0x35, NameNotAvailable = 0x40, AccessDenied = 0x5, LogonFailure = 0x52E, InvalidPrinter = 0x709;
    private const int InvalidSignature = unchecked((int)0xC000A000);

    /// <param name="seenBefore">Quantas tentativas anteriores já deram este mesmo erro.</param>
    public static Classification Classify(KnowledgeTable table, int? error, ConnectContext context, int seenBefore)
    {
        if (error is not { } code || table.FindError(code) is not { } known) return Classification.Unknown;

        var mode = context.Mode;
        var guestCanBeBlocked = mode != ServerMode.Account && context.Client.RequiresOutboundSigning;
        var client = code switch
        {
            // "Caminho não encontrado" com tudo respondendo, em modo sem senha, é o bloqueio do Convidado disfarçado.
            PathNotFound => mode == ServerMode.NoPassword && context.PortOpen == true && context.NameResolves != false
                            && context.Client.RequiresOutboundSigning,
            AccessDenied => mode != ServerMode.Account && seenBefore > 0,
            LogonFailure => mode == ServerMode.Account || (mode == ServerMode.Unknown && seenBefore > 0),
            InvalidPrinter => context.ServerApplied is { } done && table.Step("printing.share.rpc-named-pipe").Requires.All(done.Contains),
            NameNotAvailable or InvalidSignature => guestCanBeBlocked,
            _ => (known.SideByMode.TryGetValue(ServerModes.Id(mode), out var side) ? side : known.Side) == "client"
        };
        if (!client) return Classification.Server;

        var groups = known.ClientGroups
            .Where(id => table.Groups.Any(g => g.Id == id && g.Side == "client" && AppliesTo(g, mode)))
            .ToList();
        return new Classification(ErrorSide.Client, groups);
    }

    /// <summary>Modo desconhecido não exclui grupo nenhum: a confirmação mostra o que será feito.</summary>
    public static bool AppliesTo(StepGroup group, ServerMode mode) =>
        group.Mode == "both" || mode == ServerMode.Unknown || group.Mode == ServerModes.Id(mode);

    /// <summary>Os passos de um grupo do cliente que valem neste contexto (condições e dependências do servidor).</summary>
    public static IReadOnlyList<string> ClientSteps(KnowledgeTable table, StepGroup group, ConnectContext context) =>
        group.Steps
            .Where(id => !group.When.TryGetValue(id, out var when) || when != "client-requires-signing" || context.Client.RequiresOutboundSigning)
            .Where(id => table.Step(id).Requires.All(needed => context.ServerApplied?.Contains(needed) == true))
            .ToList();

    /// <summary>O que dizer à pessoa quando o problema se resolve no computador da impressora.</summary>
    private const int TimedOut = 0x5B4;   // ERROR_TIMEOUT: o limite de 90 s do próprio Automaxion

    public static string ServerGuidance(int? error) => error switch
    {
        0x43 => "Confira se a impressora está compartilhada e se o nome do compartilhamento está certo.",
        PathNotFound => "Confira se ele está ligado e na mesma rede, e reaplique o preparo (parte da rede).",
        LogonFailure or AccessDenied => "Reaplique o preparo: a forma de acesso (Convidado ou conta de impressão) não está aceitando este computador.",
        0x11B or 0x6BA or InvalidPrinter => "Reaplique o preparo: o serviço de impressão dele precisa ser ajustado e reiniciado.",
        TimedOut => "Ele demorou demais para responder: confira se está ligado, acordado e na mesma rede, e tente de novo.",
        _ => "Reaplique o preparo no computador da impressora."
    };
}
