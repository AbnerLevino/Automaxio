using AutomationPlatform.Contracts;

namespace AutomationPlatform.Tools.DemoSeeder;

/// <summary>
/// Um jeito de o atendimento acontecer: qual cenário falso, qual impressora o usuário aponta e o que ele responde.
/// O resultado NÃO é escrito aqui: sai do fluxo guiado de verdade rodando sobre os dados falsos.
/// </summary>
/// <param name="Confirms">Respostas às confirmações, na ordem (a 1ª costuma ser a correção; a 2ª, a página de teste).</param>
/// <param name="Weight">Quantas vezes mais este perfil aparece que um de peso 1.</param>
public sealed record DemoProfile(
    string Name,
    string Scenario,
    string Printer = DemoProfiles.Hp,
    bool CancelChoice = false,
    bool[]? Confirms = null,
    PhysicalActionReply[]? Physical = null,
    ResolutionAnswer[]? Resolved = null,
    Question? AbandonAt = null,
    int? Rating = null,
    string? Comment = null,
    int Weight = 1)
{
    public bool[] Confirms { get; init; } = Confirms ?? [];
    public PhysicalActionReply[] Physical { get; init; } = Physical ?? [];
    public ResolutionAnswer[] Resolved { get; init; } = Resolved ?? [];
}

public static class DemoProfiles
{
    // Os nomes das filas do DemoPrintingProvider (a HP é a USB onde os problemas acontecem; a Epson é homologada).
    public const string Hp = "HP LaserJet (demo)";
    public const string Epson = "Epson de Rede (demo)";

    private const PhysicalActionReply Done = PhysicalActionReply.Done;
    private const PhysicalActionReply Skipped = PhysicalActionReply.Skipped;
    private const ResolutionAnswer Worked = ResolutionAnswer.Worked;
    private const ResolutionAnswer StillBroken = ResolutionAnswer.StillNotWorking;

    public static IReadOnlyList<DemoProfile> All { get; } =
    [
        new("resolvido", "pausada", Confirms: [true, true], Resolved: [Worked], Rating: 5, Comment: "Rápido, nem precisei ligar.", Weight: 5),
        new("resolvido-sem-pagina", "pausada", Confirms: [true, false], Resolved: [Worked], Rating: 4, Weight: 2),
        new("spooler-reiniciado", "spooler-parado", Confirms: [true, true], Resolved: [Worked], Rating: 5, Weight: 2),
        new("recusou-corrigir", "pausada", Confirms: [false], Rating: 3, Weight: 2),
        new("papel-atolado", "papel-atolado", Physical: [Done, Skipped], Rating: 2, Comment: "Tirei o papel mas continua.", Weight: 2),
        new("papel-nao-mexeu", "papel-atolado", Physical: [Skipped], Weight: 1),
        new("offline", "offline", Rating: 3, Weight: 2),
        new("fila-presa", "fila-presa", Confirms: [true, true], Resolved: [Worked], Weight: 2),
        new("sem-porta", "sem-porta", Weight: 1),
        new("erro-dispositivo", "erro-dispositivo", Rating: 2, Weight: 1),
        new("padrao-virtual", "padrao-virtual", Confirms: [true, true], Resolved: [Worked], Weight: 1),
        new("sem-causa", "tudo-ok", Confirms: [true], Resolved: [StillBroken], Rating: 2, Weight: 2),
        new("epson-ok", "tudo-ok", Printer: Epson, Confirms: [true], Resolved: [Worked], Rating: 5, Weight: 1),
        new("varias-causas", "varias", Confirms: [true, true], Resolved: [Worked], Weight: 1),
        new("sem-acesso", "sem-acesso", Weight: 1),
        new("abandono", "pausada", AbandonAt: Question.Confirm, Weight: 2),
        new("abandono-no-fim", "spooler-parado", Confirms: [true, false], AbandonAt: Question.Resolved, Weight: 1),
        new("abandono-na-escolha", "pausada", AbandonAt: Question.Choose, Weight: 1),
        new("abandono-no-pedido-fisico", "papel-atolado", AbandonAt: Question.Physical, Weight: 1),
        new("cancelado", "tudo-ok", CancelChoice: true, Weight: 1)
    ];

    /// <summary>Sorteia um perfil respeitando os pesos.</summary>
    public static DemoProfile Pick(Random random)
    {
        var ticket = random.Next(All.Sum(p => p.Weight));
        foreach (var profile in All)
        {
            if (ticket < profile.Weight) return profile;
            ticket -= profile.Weight;
        }
        return All[^1];
    }
}
