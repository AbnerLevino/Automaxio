namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>
/// A política da versão 1: lê a tabela. Até <see cref="MaxTargetedRounds"/> rodadas dirigidas (os passos que a tabela manda
/// para o último erro); depois, o pacote completo, uma vez. Erro que a tabela não conhece vai direto ao pacote. Passo já
/// aplicado nunca é repetido. Acabou o pacote sem conectar: desiste, sem inventar mais nada.
/// </summary>
public sealed class RulesTablePolicy(KnowledgeTable table) : INextStepPolicy
{
    public const int MaxTargetedRounds = 2;

    public NextStep Decide(PolicyState state)
    {
        if (!state.PackageUsed && state.TargetedRounds < MaxTargetedRounds && state.LastError is { } error)
        {
            var steps = table.StepsFor(error).Where(s => !state.Applied.Contains(s)).ToList();
            if (steps.Count > 0) return new NextStep.Targeted(steps, error);
        }

        if (!state.PackageUsed)
        {
            var rest = table.ClientPackage.Where(s => !state.Applied.Contains(s)).ToList();
            if (rest.Count > 0) return new NextStep.Package(rest);
        }

        return new NextStep.GiveUp(state.PackageUsed
            ? "Apliquei todos os passos que conheço e a conexão continua falhando."
            : "Não há mais nada que eu saiba tentar.");
    }
}
