using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing.Drivers;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>Quais filas o cruzamento considera.</summary>
public enum TargetMode
{
    /// <summary>Sintoma "não imprime": a impressora padrão; se ela for virtual, também as físicas.</summary>
    DefaultOrPhysical,
    /// <summary>Diagnóstico completo: todas as filas.</summary>
    AllQueues,
    /// <summary>O usuário não sabe qual é a impressora: todas as filas físicas (as virtuais não levam a um equipamento).</summary>
    AllPhysical
}

/// <summary>
/// Cruza as seis verificações e conclui a causa provável. Função PURA: não consulta o Windows,
/// só interpreta o que as verificações já trouxeram, o que a torna fácil de testar.
/// <para>Prioridade (Rank menor bloqueia mais): 1 spooler parado · 2 fila pausada · 3 fila offline ·
/// 4 fila sem porta · 5 erro de dispositivo / impressora identificada sem fila instalada · 6 erro do equipamento ·
/// 7 trabalho preso · 8 padrão virtual ou ausente · 9 avisos (pouco papel/toner).</para>
/// <para>Causa × consequência: se o spooler está parado, a pausa ou o offline de uma fila, os trabalhos
/// acumulados são EFEITO, não uma segunda causa; "trabalho preso" só vira causa quando o spooler roda.</para>
/// </summary>
public static class CauseAnalyzer
{
    /// <param name="onlyPrinter">Quando o usuário escolheu a impressora, só ela é alvo. Causas do sistema todo continuam valendo.</param>
    /// <param name="drivers">Catálogo de pacotes de driver; null = o embutido (<see cref="DriverCatalog.Default"/>).</param>
    public static ScenarioAnalysis Analyze(PrintingSnapshot s, TargetMode mode, string? onlyPrinter = null, IDriverPackageSource? drivers = null) =>
        AnalyzeCore(s, mode, onlyPrinter is null ? null : new[] { onlyPrinter }, drivers ?? DriverCatalog.Default);

    /// <summary>
    /// O usuário marcou UMA OU MAIS impressoras para analisar: só elas são alvo (a causa principal é a mais grave entre todas).
    /// Causas do sistema todo (como o serviço de impressão parado) continuam valendo.
    /// </summary>
    public static ScenarioAnalysis Analyze(PrintingSnapshot s, IReadOnlyCollection<string> onlyPrinters, IDriverPackageSource? drivers = null) =>
        AnalyzeCore(s, TargetMode.DefaultOrPhysical, onlyPrinters, drivers ?? DriverCatalog.Default);

    private static ScenarioAnalysis AnalyzeCore(
        PrintingSnapshot s, TargetMode mode, IReadOnlyCollection<string>? only, IDriverPackageSource drivers)
    {
        var notes = new List<string>();
        var assessments = Or(s.PrinterState.Facts);
        List<PrinterAssessment> targets;
        if (only is not null)
        {
            // O usuário escolheu: vale a escolha dele, mesmo que não seja a impressora padrão (ou que seja virtual).
            targets = assessments.Where(a => only.Contains(a.Printer.Name, StringComparer.OrdinalIgnoreCase)).ToList();
            notes.Add(only.Count == 1
                ? $"Foi avaliada só a impressora escolhida: '{only.First()}'."
                : $"Foram avaliadas só as impressoras escolhidas: {string.Join(", ", only.Select(n => $"'{n}'"))}.");
        }
        else
            targets = SelectTargets(s, assessments, mode, notes);
        var targetNames = targets.Select(t => t.Printer.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var causes = new List<ProbableCause>();

        // 1. Spooler: bloqueia todas as filas.
        var spoolerDown = s.Spooler is { Verdict: CheckVerdict.Problem, Facts: not null };
        if (spoolerDown)
        {
            causes.Add(new ProbableCause(
                CauseCodes.SpoolerNotRunning, 1,
                "O serviço de impressão (Spooler) não está em execução",
                s.Spooler.Findings.FirstOrDefault()?.Description ?? "O Windows reporta o Spooler fora de execução.",
                Confidence.Confirmed, Severity.High, true, null, PrinterActionIds.RestartSpooler,
                s.Spooler.Recommendations.FirstOrDefault()?.Text ?? "Inicie o serviço 'Spooler de Impressão'.",
                Ev("spooler", s.Spooler.Evidence, "")));
        }

        // 2, 3, 6, 9. Estado de cada fila alvo.
        foreach (var a in targets)
        {
            var name = a.Printer.Name;
            var evidence = Ev("state", s.PrinterState.Evidence, $"Fila '{name}'");

            if (a.Paused)
                causes.Add(new ProbableCause(CauseCodes.PrinterPaused, 2,
                    $"A fila '{name}' está pausada",
                    $"O Windows reporta a fila '{name}' como pausada: nada sai dela até ser retomada.",
                    Confidence.Confirmed, Severity.High, true, name, PrinterActionIds.ResumePrinter,
                    $"Abra a fila de '{name}' e escolha retomar a impressão.", evidence));

            if (a.Offline)
                causes.Add(new ProbableCause(CauseCodes.PrinterOffline, 3,
                    $"A fila '{name}' está offline",
                    $"O Windows reporta a fila '{name}' como offline.",
                    Confidence.Confirmed, Severity.High, true, name, PrinterActionIds.SetPrinterOnline,
                    $"Confira se '{name}' está ligada e conectada. Se estiver, desmarque \"Usar impressora offline\" na fila.", evidence));

            if (a.EquipmentError is { } error)
            {
                var warning = a.Printer.DetectedErrorState is 3 or 5;
                causes.Add(new ProbableCause(
                    warning ? CauseCodes.EquipmentWarning : CauseCodes.EquipmentError,
                    warning ? 9 : 6,
                    warning ? $"Aviso em '{name}': {error}" : $"A impressora '{name}' reporta: {error}",
                    $"Segundo o Windows, no equipamento '{name}': {error}.",
                    Confidence.Confirmed, warning ? Severity.Medium : Severity.High, !warning, name, null,
                    $"Verifique o equipamento '{name}': {error}.", evidence));
            }
        }

        // 4. Fila sem porta.
        foreach (var p in Or(s.Port.Facts).Where(p => p.Kind == PortKind.None && targetNames.Contains(p.PrinterName)))
            causes.Add(new ProbableCause(CauseCodes.PrinterNoPort, 4,
                $"A fila '{p.PrinterName}' não tem porta configurada",
                $"O Windows não informa porta para a fila '{p.PrinterName}'; ela não consegue enviar trabalhos a um equipamento.",
                Confidence.Confirmed, Severity.High, true, p.PrinterName, null,
                $"Abra as propriedades de '{p.PrinterName}', aba Portas, e escolha a porta correta do equipamento.",
                Ev("port", s.Port.Evidence, $"Fila '{p.PrinterName}'")));

        // 5. Dispositivo com erro (o Windows não liga o dispositivo a uma fila, então vale para o sistema).
        foreach (var d in Or(s.DeviceError.Facts))
        {
            var code = d.ErrorCode ?? 0;
            causes.Add(new ProbableCause(CauseCodes.DeviceError, 5,
                $"O Windows reporta erro no dispositivo '{d.Name}'",
                $"Código {code}: {DeviceErrorCodes.Describe(code)}.",
                Confidence.Confirmed, Severity.High, true, null, null,
                $"Abra o Gerenciador de Dispositivos, localize '{d.Name}' e verifique o estado do driver (código {code}).",
                Ev("device", s.DeviceError.Evidence, $"Dispositivo '{d.Name}'")));
        }

        // 5b. Impressora identificada por USB, sem fila nenhuma instalada (o driver genérico ligou sem erro, falta
        // o do fabricante). Diferente do item 5: ali o Windows nem reconhece o dispositivo (erro de código).
        // Ação candidata só quando o catálogo de drivers tem PACOTE para o modelo identificado (modelo conhecido sem pacote não basta).
        foreach (var o in Or(s.Identification?.Orphans))
        {
            var model = o.Identified ? o.ModelText : "modelo não identificado";
            var candidateAction = drivers.Match(o)?.Package?.ActionId;
            causes.Add(new ProbableCause(CauseCodes.ImpressoraNaoInstalada, 5,
                $"Falta instalar o driver da impressora na porta {o.PortName} ({model})",
                o.Identified
                    ? $"O Windows reconhece o equipamento ({o.SourceLabel}), mas não existe fila instalada para ele."
                    : "O Windows reconhece um equipamento USB de impressora nessa porta, mas não existe fila instalada e não foi possível identificar o modelo.",
                o.Identified ? Confidence.Confirmed : Confidence.Probable, Severity.High, true, null, candidateAction,
                candidateAction is not null
                    ? $"O Automaxion pode instalar o driver de {model} para você."
                    : $"Instale o driver do modelo {model} (o Automaxion ainda não tem um pacote disponível para ele).",
                Ev("device", s.DeviceError.Evidence, "Impressora USB sem fila instalada")));
        }

        // 7. Trabalho preso: só é causa própria se o spooler está rodando.
        if (!spoolerDown)
        {
            foreach (var q in Or(s.Queue.Facts).Where(q => q.StuckJobs > 0 && targetNames.Contains(q.PrinterName)))
                causes.Add(new ProbableCause(CauseCodes.StuckJobs, 7,
                    $"Há {q.StuckJobs} trabalho(s) preso(s) na fila '{q.PrinterName}'",
                    $"O Windows marca {q.StuckJobs} de {q.TotalJobs} trabalho(s) como em erro, em exclusão ou bloqueado(s).",
                    Confidence.Confirmed, Severity.High, true, q.PrinterName, PrinterActionIds.CancelStuckJobs,
                    $"Abra a fila de '{q.PrinterName}' e cancele os trabalhos com erro. Se não saírem, reinicie o serviço de impressão.",
                    Ev("queue", s.Queue.Evidence, $"Fila '{q.PrinterName}'")));
        }

        // 8. Padrão ausente ou virtual: o documento enviado sem escolher pode ir para o lugar errado. É AVISO, não impede de
        //    imprimir (decisão do autor, plano "ark"): o conserto é o "Usar como padrão" no cartão da impressora.
        if (s.DefaultPrinter is { Verdict: CheckVerdict.Healthy, Facts: { } d0 }
            && (d0.DefaultName is null || (d0.DefaultIsVirtual == true && d0.PhysicalQueueCount > 0)))
        {
            var physicalNames = assessments.Where(a => !a.IsVirtual).Select(a => a.Printer.Name).ToList();
            var suggestion = physicalNames.Count == 1 ? physicalNames[0] : null;
            var evidence = Ev("default", s.DefaultPrinter.Evidence, "");
            var which = suggestion is null ? "a impressora desejada" : $"'{suggestion}'";

            if (d0.DefaultName is null)
                causes.Add(new ProbableCause(CauseCodes.NoDefaultPrinter, 8,
                    "Nenhuma impressora está definida como padrão",
                    "O Windows não tem nenhuma fila marcada como padrão; programas que imprimem sem perguntar podem não achar destino.",
                    Confidence.Confirmed, Severity.Low, false, suggestion, PrinterActionIds.SetDefaultPrinter,
                    $"Defina {which} como padrão em Configurações > Impressoras e scanners.", evidence));
            else
                causes.Add(new ProbableCause(CauseCodes.DefaultIsVirtual, 8,
                    $"A impressora padrão é virtual ('{d0.DefaultName}'), mas há impressora física instalada",
                    $"Documentos enviados sem escolher a impressora vão para '{d0.DefaultName}', que não leva a um equipamento.",
                    Confidence.Probable, Severity.Low, false, suggestion, PrinterActionIds.SetDefaultPrinter,
                    $"Defina {which} como padrão em Configurações > Impressoras e scanners.", evidence));
        }

        // Verificações que não puderam avaliar: a causa delas, se existir, não foi considerada.
        foreach (var part in s.Parts().Where(p => p.Verdict == CheckVerdict.NotEvaluable))
            notes.Add($"A verificação \"{part.Label}\" não pôde ser avaliada; uma causa nessa área não foi considerada.");

        if (mode == TargetMode.DefaultOrPhysical && assessments.All(a => a.IsVirtual))
            notes.Add("Não há impressora física instalada, só filas virtuais; para saber se o Windows reconhece o equipamento, rode printing.device-recognition.");

        var ordered = causes.OrderBy(c => c.Rank).ThenBy(c => c.PrinterName, StringComparer.OrdinalIgnoreCase).ToList();
        return new ScenarioAnalysis(ordered, Consequences(s, ordered, spoolerDown), targets.Select(t => t.Printer.Name).ToList(), notes);
    }

    private static List<PrinterAssessment> SelectTargets(
        PrintingSnapshot s, IReadOnlyList<PrinterAssessment> all, TargetMode mode, List<string> notes)
    {
        if (mode == TargetMode.AllQueues) return all.ToList();
        if (mode == TargetMode.AllPhysical) return all.Where(a => !a.IsVirtual).ToList();

        var physical = all.Where(a => !a.IsVirtual).ToList();
        if (s.DefaultPrinter.Facts?.DefaultName is not { } defaultName) return physical;

        var targets = all.Where(a => string.Equals(a.Printer.Name, defaultName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (s.DefaultPrinter.Facts.DefaultIsVirtual == true)
            targets.AddRange(physical.Where(p => !targets.Contains(p)));
        else
        {
            var others = physical.Where(p => !targets.Contains(p)).Select(p => $"'{p.Printer.Name}'").ToList();
            if (others.Count > 0)
                notes.Add($"Foi avaliada a impressora padrão. Outras filas físicas não foram avaliadas como alvo: {string.Join(", ", others)}.");
        }
        return targets;
    }

    /// <summary>Trabalhos parados que são EFEITO de spooler parado, fila pausada ou offline.</summary>
    private static List<string> Consequences(PrintingSnapshot s, IReadOnlyList<ProbableCause> causes, bool spoolerDown)
    {
        var result = new List<string>();
        var queues = Or(s.Queue.Facts).Where(q => q.TotalJobs > 0).ToList();

        if (spoolerDown)
        {
            foreach (var q in queues)
                result.Add($"{q.TotalJobs} trabalho(s) parado(s) na fila '{q.PrinterName}', provavelmente por causa do serviço de impressão parado.");
            return result;
        }

        foreach (var cause in causes.Where(c => c.Code is CauseCodes.PrinterPaused or CauseCodes.PrinterOffline))
        {
            var why = cause.Code == CauseCodes.PrinterPaused ? "a fila estar pausada" : "a fila estar offline";
            foreach (var q in queues.Where(q => string.Equals(q.PrinterName, cause.PrinterName, StringComparison.OrdinalIgnoreCase)))
                result.Add($"{q.TotalJobs} trabalho(s) parado(s) na fila '{q.PrinterName}', provavelmente por causa de {why}.");
        }
        return result;
    }

    private static IReadOnlyList<T> Or<T>(IReadOnlyList<T>? list) => list ?? Array.Empty<T>();

    private static IReadOnlyList<string> Ev(string key, IEnumerable<Evidence> evidence, string startsWith) =>
        evidence.Where(e => e.Description.StartsWith(startsWith, StringComparison.OrdinalIgnoreCase))
                .Select(e => $"{key}:{e.Id}").ToList();
}
