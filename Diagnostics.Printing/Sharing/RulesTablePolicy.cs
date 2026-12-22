namespace AutomationPlatform.Diagnostics.Printing.Sharing;

/// <summary>
/// A política da versão 1: classifica o erro (ver <see cref="ErrorClassifier"/>) e decide. Problema do servidor nunca vira
/// mudança no cliente. Problema do cliente: até <see cref="MaxTargetedRounds"/> rodadas com os grupos daquele erro e depois o
/// pacote com o que falta. Passo já tentado não se repete.
/// </summary>
public sealed class RulesTablePolicy(KnowledgeTable table, ConnectContext context) : INextStepPolicy
{
    public const int MaxTargetedRounds = 2;
    private const int NameNotAvailable = 0x40;

    public NextStep Decide(PolicyState state)
    {
        // "Nome de rede não disponível" pode ser só o serviço do servidor voltando: tenta uma vez sem mexer em nada.
        if (state.LastError == NameNotAvailable && state.SeenBefore == 0) return new NextStep.Retry();

        var classification = ErrorClassifier.Classify(table, state.LastError, context, state.SeenBefore);
        if (classification.Side == ErrorSide.Server) return ServerSide(state.LastError);

        if (classification.Side == ErrorSide.Client)
        {
            if (classification.Groups.Count == 0)
                return table.FindError(state.LastError!.Value)!.ClientGroups.Count == 0
                    ? new NextStep.GiveUp("Este erro não tem correção automática: instale o driver da impressora à mão neste computador e tente de novo.")
                    : ServerSide(state.LastError);   // o que corrigiria não vale no modo deste servidor
            if (!state.PackageUsed && state.TargetedRounds < MaxTargetedRounds)
            {
                var plan = Plan(state, g => classification.Groups.Contains(g.Id));
                if (plan.Count > 0) return new NextStep.Targeted(plan, state.LastError!.Value);
            }
        }

        if (!state.PackageUsed)
        {
            var rest = Plan(state, _ => true);
            if (rest.Count > 0) return new NextStep.Package(rest);
        }

        return new NextStep.GiveUp(state.PackageUsed
            ? "Apliquei todos os passos que conheço e a conexão continua falhando."
            : "Não há mais nada que eu saiba tentar.");
    }

    private static NextStep.ServerSide ServerSide(int? error) => new(error, ErrorClassifier.ServerGuidance(error));

    private List<GroupPlan> Plan(PolicyState state, Func<StepGroup, bool> wanted) =>
        table.Groups
            .Where(g => g.Side == "client" && !g.Always && wanted(g) && ErrorClassifier.AppliesTo(g, context.Mode))
            .Select(g => new GroupPlan(g.Id, ErrorClassifier.ClientSteps(table, g, context).Where(s => !state.Tried.Contains(s)).ToList()))
            .Where(p => p.Steps.Count > 0)
            .ToList();
}
