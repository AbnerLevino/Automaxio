using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// Grava o atendimento enquanto ele acontece: cada evento do fluxo e cada pergunta com a resposta do usuário,
/// com horário. Fica entre o fluxo e o mundo (embrulha o <see cref="IProgress{T}"/> dos eventos e o
/// <see cref="IUserInteraction"/>), então o fluxo não precisa lembrar de anotar nada.
/// Pode ser lido enquanto o fluxo roda (para salvar um rascunho), por isso é protegido por trava.
/// </summary>
public sealed class GuidedTimeline(TimeProvider clock)
{
    private readonly List<TimelineEntry> _entries = [];

    public IReadOnlyList<TimelineEntry> Snapshot()
    {
        lock (_entries) return [.. _entries];
    }

    public void Add(TimelineKind kind, string text, IReadOnlyDictionary<string, string>? data = null)
    {
        var entry = new TimelineEntry(clock.GetUtcNow(), kind, text, data);
        lock (_entries) _entries.Add(entry);
    }

    /// <summary>Repassa os eventos a <paramref name="inner"/> e anota cada um.</summary>
    public IProgress<GuidedEvent> Wrap(IProgress<GuidedEvent> inner) => new RecordingEvents(this, inner);

    /// <summary>Repassa as perguntas a <paramref name="inner"/> e anota a pergunta e a resposta.</summary>
    public IUserInteraction Wrap(IUserInteraction inner) => new RecordingInteraction(this, inner);

    internal void Record(GuidedEvent e)
    {
        switch (e)
        {
            case Narration n: Add(TimelineKind.Narration, n.Message); break;
            case TechnicalNote t: Add(TimelineKind.TechnicalNote, t.Message); break;
            case ConnectionChecked c: Add(TimelineKind.TechnicalNote, c.Message, c.Data); break;
            case StepStarted s: Add(TimelineKind.StepStarted, s.Label, D("step", s.Key)); break;
            case StepFinished s:
                Add(TimelineKind.StepFinished, $"{s.Label}: {s.Summary}", D("step", s.Key, "verdict", s.Verdict.ToString()));
                break;
            case PrintersFound p:
                Add(TimelineKind.PrintersFound, p.Printers.Count == 0
                    ? "Nenhuma impressora encontrada."
                    : "Impressoras encontradas: " + string.Join(", ", p.Printers.Select(Describe)) + ".",
                    D("count", p.Printers.Count.ToString(),
                      "physical", Join(p.Printers.Where(x => !x.IsVirtual)),
                      "virtual", Join(p.Printers.Where(x => x.IsVirtual)),
                      "default", p.Printers.FirstOrDefault(x => x.IsDefault == true)?.Name));
                break;
            case PrinterStateChanged c:
                Add(TimelineKind.PrinterStateChanged, $"{c.Name}: {c.StateText}", D("printer", c.Name, "state", c.State.ToString()));
                break;
            case PrinterDriversFound found:
                foreach (var d in found.Drivers)
                    Add(TimelineKind.DriverFound,
                        d.DriverName is null ? $"{d.PrinterName}: o Windows não informou o driver."
                            : $"{d.PrinterName}: driver '{d.DriverName}'{(d.DriverVersion is null ? "" : $" versão {d.DriverVersion}")}.",
                        D("printer", d.PrinterName, "driver", d.DriverName, "version", d.DriverVersion, "manufacturer", d.Manufacturer));
                break;
            case CauseFound c:
                Add(TimelineKind.CauseFound, $"{c.Title}: {c.Description}",
                    D("code", c.Code, "title", c.Title, "printer", c.PrinterName, "action", c.CandidateActionId));
                break;
            case NoCauseFound n: Add(TimelineKind.NoCauseFound, n.Message); break;
            case ActionFinished a:
                Add(TimelineKind.Action, $"{a.Record.DisplayName}: {a.Record.Summary}",
                    D("action", a.Record.ActionId, "status", a.Record.Status.ToString(), "printer", a.Record.PrinterName,
                      "confirmed", a.Record.Confirmed ? "true" : "false"));
                break;
            case FlowClosed f:
                Add(TimelineKind.Closing, f.Closing.Message, D("result", f.Closing.Result.ToString(), "basis", f.Closing.Basis.ToString()));
                break;
        }
    }

    /// <summary>Separador de listas dentro de <see cref="TimelineEntry.Data"/>. Nomes de fila do Windows não contêm "|".</summary>
    public const string ListSeparator = " | ";

    private static string? Join(IEnumerable<PrinterCard> printers)
    {
        var names = printers.Select(p => p.Name).ToList();
        return names.Count == 0 ? null : string.Join(ListSeparator, names);
    }

    private static string Describe(PrinterCard p)
    {
        var tags = new List<string>();
        if (p.IsVirtual) tags.Add("virtual");
        if (p.IsDefault == true) tags.Add("padrão");
        return tags.Count == 0 ? p.Name : $"{p.Name} ({string.Join(", ", tags)})";
    }

    /// <summary>Monta os dados em pares chave/valor, deixando de fora os valores nulos.</summary>
    internal static IReadOnlyDictionary<string, string> D(params string?[] pairs)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i + 1 < pairs.Length; i += 2)
            if (pairs[i] is { } key && pairs[i + 1] is { } value) data[key] = value;
        return data;
    }

    private sealed class RecordingEvents(GuidedTimeline timeline, IProgress<GuidedEvent> inner) : IProgress<GuidedEvent>
    {
        public void Report(GuidedEvent value)
        {
            timeline.Record(value);
            inner.Report(value);
        }
    }

    private sealed class RecordingInteraction(GuidedTimeline timeline, IUserInteraction inner) : IUserInteraction
    {
        public async Task<bool> ConfirmAsync(ConfirmationPrompt prompt, CancellationToken cancellationToken)
        {
            timeline.Add(TimelineKind.Question, prompt.Text, D("type", "confirm", "action", prompt.ActionId));
            var yes = await inner.ConfirmAsync(prompt, cancellationToken);
            timeline.Add(TimelineKind.Answer, yes ? "Sim" : "Não", D("type", "confirm", "answer", yes ? "yes" : "no"));
            return yes;
        }

        public async Task<Choice?> ChooseAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken)
        {
            timeline.Add(TimelineKind.Question, question, D("type", "choose", "options", string.Join(" | ", options.Select(o => o.Label))));
            var choice = await inner.ChooseAsync(question, options, cancellationToken);
            timeline.Add(TimelineKind.Answer, choice?.Label ?? "Cancelou", D("type", "choose", "answer", choice?.Id ?? "cancel"));
            return choice;
        }

        public async Task<IReadOnlyList<Choice>?> ChooseManyAsync(string question, IReadOnlyList<Choice> options, CancellationToken cancellationToken)
        {
            timeline.Add(TimelineKind.Question, question, D("type", "choose", "multiple", "true", "options", string.Join(" | ", options.Select(o => o.Label))));
            var chosen = await inner.ChooseManyAsync(question, options, cancellationToken);
            timeline.Add(TimelineKind.Answer, chosen is null ? "Cancelou" : string.Join(", ", chosen.Select(c => c.Label)),
                D("type", "choose", "multiple", "true", "answer", chosen is null ? "cancel" : string.Join(" | ", chosen.Select(c => c.Id))));
            return chosen;
        }

        public async Task<PhysicalActionReply> RequestPhysicalActionAsync(string instruction, CancellationToken cancellationToken)
        {
            timeline.Add(TimelineKind.Question, instruction, D("type", "physical"));
            var reply = await inner.RequestPhysicalActionAsync(instruction, cancellationToken);
            var text = reply switch
            {
                PhysicalActionReply.Done => "Fiz",
                PhysicalActionReply.Skipped => "Não consegui",
                _ => "Cancelou"
            };
            timeline.Add(TimelineKind.Answer, text, D("type", "physical", "answer", reply.ToString()));
            return reply;
        }

        /// <summary>
        /// A pergunta vai para a linha do tempo, mas o que a pessoa digitou NÃO: pode ser uma senha, ou o endereço de um
        /// computador do cliente. O relatório só sabe que ela respondeu (ou cancelou).
        /// </summary>
        public async Task<string?> AskTextAsync(TextPrompt prompt, CancellationToken cancellationToken)
        {
            timeline.Add(TimelineKind.Question, prompt.Question, D("type", "text"));
            var text = await inner.AskTextAsync(prompt, cancellationToken);
            timeline.Add(TimelineKind.Answer, text is null ? "Cancelou" : "(informado)", D("type", "text", "answer", text is null ? "cancel" : "given"));
            return text;
        }

        /// <summary>O cartão da impressora instalada: pergunta e resposta na linha do tempo (o efeito de salvar vai em "actions").</summary>
        public async Task<PrinterCardReply> ReviewInstalledPrinterAsync(InstalledPrinterCard card, CancellationToken cancellationToken)
        {
            timeline.Add(TimelineKind.Question, $"Sua impressora está no Windows: '{card.Name}' na porta {card.Port}.",
                D("type", "printer-card", "printer", card.Name, "port", card.Port, "default", card.IsDefault ? "true" : "false"));
            var reply = await inner.ReviewInstalledPrinterAsync(card, cancellationToken);
            var text = reply.Command switch
            {
                PrinterCardCommand.Save => $"Salvar: nome '{reply.Name}'{(reply.MakeDefault ? ", usar como padrão" : "")}",
                PrinterCardCommand.PrintTestPage => "Imprimir página de teste",
                _ => "Seguir"
            };
            timeline.Add(TimelineKind.Answer, text, D("type", "printer-card", "answer", reply.Command.ToString()));
            return reply;
        }

        public async Task<ResolutionAnswer> AskIfResolvedAsync(string question, CancellationToken cancellationToken)
        {
            timeline.Add(TimelineKind.Question, question, D("type", "resolved"));
            var answer = await inner.AskIfResolvedAsync(question, cancellationToken);
            var text = answer switch
            {
                ResolutionAnswer.Worked => "Funcionou",
                ResolutionAnswer.StillNotWorking => "Continua sem funcionar",
                ResolutionAnswer.PrintedBlankOrWrong => "Saiu em branco ou errada",
                ResolutionAnswer.NothingPrinted => "Não saiu nada",
                _ => "Não consegui testar"
            };
            timeline.Add(TimelineKind.Answer, text, D("type", "resolved", "answer", answer.ToString()));
            return answer;
        }
    }
}
