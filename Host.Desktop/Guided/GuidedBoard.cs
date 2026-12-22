using AutomationPlatform.Contracts;

namespace AutomationPlatform.Host.Desktop.Guided;

public enum StepStatus { Running, Healthy, Problem, NotEvaluable }

/// <summary>O que mudou numa verificação desde a rodada anterior (só existe depois de uma correção).</summary>
public enum StepChange
{
    None,
    /// <summary>"corrigido agora": era problema, uma correção do programa rodou e agora está bem.</summary>
    Corrected,
    /// <summary>"resolvido agora": era problema e deixou de ser, sem ação do programa (a pessoa fechou a tampa, por exemplo).</summary>
    Resolved
}

/// <param name="Detail">O comando equivalente e o valor lido, para o "Ver mais"; null = a verificação não trouxe detalhe.</param>
/// <param name="PreviousSummary">O que a rodada anterior tinha dito desta verificação (só quando <paramref name="Change"/> não é None): o "antes".</param>
public sealed record StepRow(
    string Key, string Label, StepStatus Status, string? Summary,
    StepDetail? Detail = null, StepChange Change = StepChange.None, string? PreviousSummary = null);

public sealed record PrinterRow(string Name, bool IsVirtual, bool? IsDefault, PrinterCardState State, string StateText);

/// <summary>Quantas verificações há de cada tipo (as pílulas "4 ok · 2 com problema · 1 não deu para ver").</summary>
public sealed record StepCounts(int Healthy, int Problem, int NotEvaluable, int Running)
{
    public int Total => Healthy + Problem + NotEvaluable + Running;
}

/// <summary>
/// O "quadro" ao vivo da tela: as impressoras (cartões), as verificações e as causas achadas. É só estado:
/// recebe os eventos do fluxo e diz se algo mudou. Quem desenha é a tela. Sem WPF, então dá para testar.
/// <para>Uma "rodada" é uma passada pelas sete verificações. A segunda rodada (depois de uma correção) lembra o que
/// a primeira disse, para marcar o que mudou.</para>
/// </summary>
public sealed class GuidedBoard
{
    private readonly List<StepRow> _steps = [];
    private readonly List<PrinterRow> _printers = [];
    private readonly List<ConnectionCard> _connections = [];
    private readonly List<RankedCause> _causes = [];
    private readonly List<ActionRecord> _actions = [];

    /// <summary>A rodada anterior, por chave: o status e o resumo que cada verificação teve.</summary>
    private Dictionary<string, (StepStatus Status, string? Summary)> _previous = [];
    /// <summary>As verificações cuja causa foi alvo de uma correção do programa antes da rodada atual.</summary>
    private HashSet<string> _appliedKeys = [];
    /// <summary>As verificações cuja causa foi alvo de uma correção na rodada atual (valem a partir da próxima).</summary>
    private HashSet<string> _applied = [];

    /// <summary>De qual verificação cada correção cuidou (a verificação da causa que ela resolveria).</summary>
    private readonly Dictionary<(string ActionId, string? Printer), string> _actionSteps = [];

    public IReadOnlyList<StepRow> Steps => _steps;
    public IReadOnlyList<PrinterRow> Printers => _printers;

    /// <summary>O modelo de cada impressora USB (o cartão à vista na coluna da direita); vazio = nada a dizer.</summary>
    public IReadOnlyList<ConnectionCard> Connections => _connections;

    /// <summary>Uma correção do programa já rodou: dali em diante, "nada foi mudado no seu computador" deixa de ser verdade.</summary>
    public bool HasApplied { get; private set; }

    /// <summary>A verificação (na rodada atual) de que a correção <paramref name="record"/> cuidou; null = não se sabe ou a ação não tem verificação própria.</summary>
    public StepRow? StepFor(ActionRecord record) =>
        _actionSteps.TryGetValue((record.ActionId, record.PrinterName?.ToUpperInvariant()), out var key)
            ? _steps.FirstOrDefault(s => s.Key == key)
            : null;

    /// <summary>As causas da rodada atual, em ordem. Só vale depois de <see cref="HasRanking"/>.</summary>
    public IReadOnlyList<RankedCause> Causes => _causes;

    /// <summary>Os resultados das correções que o programa fez (para o cartão "O que eu fiz").</summary>
    public IReadOnlyList<ActionRecord> Actions => _actions;

    /// <summary>1 na primeira passada pelas verificações; 2 depois de corrigir e conferir de novo.</summary>
    public int Round { get; private set; }

    /// <summary>A rodada atual já tem o cruzamento das causas (a lista pode estar vazia).</summary>
    public bool HasRanking { get; private set; }

    /// <summary>Esta é a conferência depois de uma correção ou de uma ação de uma pessoa.</summary>
    public bool IsRecheck => Round > 1;

    public RankedCause? ActiveCause => _causes.FirstOrDefault(c => c.IsActive);

    /// <summary>Nenhuma causa que impeça de imprimir (avisos de pouco papel ou toner não contam). Só vale com o cruzamento feito.</summary>
    public bool HasNoBlockingCause => HasRanking && !_causes.Any(c => c.IsBlocking);

    /// <summary>Primeira rodada sem nenhuma causa: o quadro mostra "Não encontrei problema" (e nunca diz que funciona).</summary>
    public bool NoCauseFound => HasNoBlockingCause && !IsRecheck;

    /// <summary>Depois da conferência, nada impede de imprimir. É a leitura do computador, não a palavra do usuário.</summary>
    public bool ResolvedByReading => HasNoBlockingCause && IsRecheck;

    /// <summary>Quantas verificações a rodada atual terá, como o fluxo informou; 0 = não se sabe.</summary>
    public int ExpectedSteps { get; private set; }

    /// <summary>A rodada ainda não terminou: alguma verificação roda agora ou faltam verificações a começar (entre uma e outra não há "pronto").</summary>
    public bool IsVerifying => _steps.Any(s => s.Status == StepStatus.Running) || _steps.Count < ExpectedSteps;

    public StepCounts Counts => new(
        _steps.Count(s => s.Status == StepStatus.Healthy), _steps.Count(s => s.Status == StepStatus.Problem),
        _steps.Count(s => s.Status == StepStatus.NotEvaluable), _steps.Count(s => s.Status == StepStatus.Running));

    /// <summary>As verificações que o programa corrigiu na última conferência ("corrigido agora").</summary>
    public IEnumerable<StepRow> CorrectedSteps => _steps.Where(s => s.Change == StepChange.Corrected);

    /// <summary>Aplica um evento. Devolve true se o quadro mudou (a tela precisa redesenhar).</summary>
    public bool Apply(GuidedEvent e)
    {
        switch (e)
        {
            case StepStarted s:
                // Uma etapa que já existe volta a começar: é uma nova rodada (reverificação). Recomeça a lista,
                // guardando o que a anterior disse para marcar o que mudou.
                if (_steps.Any(r => r.Key == s.Key)) StartNewRound();
                else if (Round == 0) Round = 1;
                if (s.Total > 0) ExpectedSteps = s.Total;
                _steps.Add(new StepRow(s.Key, s.Label, StepStatus.Running, null));
                return true;

            case StepFinished f:
                var at = _steps.FindIndex(r => r.Key == f.Key);
                var done = WithChange(new StepRow(f.Key, f.Label, StatusOf(f.Verdict), f.Summary, f.Detail));
                if (at >= 0) _steps[at] = done; else _steps.Add(done);
                return true;

            case CausesRanked r:
                _causes.Clear();
                _causes.AddRange(r.Causes);
                HasRanking = true;
                return true;

            case ActionApplied a:
                // A causa que a ação resolveria diz em qual verificação procurar a mudança na próxima rodada.
                foreach (var cause in _causes.Where(c => c.CandidateActionId == a.ActionId && SamePrinter(c.PrinterName, a.PrinterName)))
                {
                    _applied.Add(cause.StepKey);
                    _actionSteps[(a.ActionId, a.PrinterName?.ToUpperInvariant())] = cause.StepKey;
                }
                HasApplied = true;
                return true;

            case ActionFinished f:
                _actions.Add(f.Record);
                return Round > 0;   // fluxos sem verificações (o compartilhamento) não têm quadro para redesenhar

            case PrintersFound p:
                _printers.Clear();
                _printers.AddRange(p.Printers.Select(c => new PrinterRow(c.Name, c.IsVirtual, c.IsDefault, c.State, c.StateText)));
                return true;

            case ConnectionChecked { Card: { } card }:
                var at2 = _connections.FindIndex(x => string.Equals(x.PrinterName, card.PrinterName, StringComparison.OrdinalIgnoreCase));
                if (at2 >= 0) _connections[at2] = card; else _connections.Add(card);
                return true;

            case PrinterStateChanged c:
                var i = _printers.FindIndex(r => string.Equals(r.Name, c.Name, StringComparison.OrdinalIgnoreCase));
                if (i < 0) return false;
                _printers[i] = _printers[i] with { State = c.State, StateText = c.StateText };
                return true;

            default:
                return false;
        }
    }

    private void StartNewRound()
    {
        _previous = _steps.ToDictionary(r => r.Key, r => (r.Status, r.Summary));
        _appliedKeys = _applied;
        _applied = [];
        _steps.Clear();
        _causes.Clear();
        _connections.Clear();
        HasRanking = false;
        Round++;
    }

    /// <summary>Marca o que mudou: era problema na rodada anterior e agora está bem.</summary>
    private StepRow WithChange(StepRow row)
    {
        if (!IsRecheck || row.Status != StepStatus.Healthy) return row;
        if (!_previous.TryGetValue(row.Key, out var before) || before.Status != StepStatus.Problem) return row;
        return row with
        {
            Change = _appliedKeys.Contains(row.Key) ? StepChange.Corrected : StepChange.Resolved,
            PreviousSummary = before.Summary
        };
    }

    private static bool SamePrinter(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static StepStatus StatusOf(CheckVerdict verdict) => verdict switch
    {
        CheckVerdict.Healthy => StepStatus.Healthy,
        CheckVerdict.Problem => StepStatus.Problem,
        _ => StepStatus.NotEvaluable
    };
}
