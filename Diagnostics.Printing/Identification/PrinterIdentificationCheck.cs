using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing.Identification;

/// <summary>
/// Descobre o modelo de cada impressora USB só lendo (filas, dispositivos USB de impressão, USB com erro).
/// Regras de decisão em <see cref="UsbPrinterIdentifier"/>; aqui só se lê, se monta a evidência e se escolhe o veredito:
/// Problem quando há impressora USB presente SEM driver OU identificada sem fila instalada (órfã).
/// Fila diferente do USB vira achado (aviso), não problema.
/// </summary>
public sealed class PrinterIdentificationCheck(
    IPrintSystemProvider system, IPrinterConnectionProvider connection, UsbIdentityTable? table = null)
    : ICheck<UsbIdentificationFacts>
{
    public const string CheckId = "printing.usb-identification";
    private const string QueuesSource = "Filas de impressão (WMI Win32_Printer)";
    private const string DevicesSource = "Dispositivos USB de impressão (SetupAPI + registro, inclui os desconectados)";
    private const string ProblemsSource = "Dispositivos USB presentes com erro (SetupAPI)";

    private readonly UsbIdentityTable _table = table ?? UsbIdentityTable.Default;

    public string Id => CheckId;
    public string DisplayName => "Modelo da impressora conectada por USB";

    public async Task<CheckResult<UsbIdentificationFacts>> RunAsync(
        IProgress<DiagnosticProgress> progress, CancellationToken cancellationToken)
    {
        CheckProgress.Say(progress, "Vou ver, só lendo, qual modelo de impressora está ligado em cada porta USB.");
        var queues = await system.GetPrinterStatesAsync(cancellationToken);
        var devices = await connection.GetUsbPrintDevicesAsync(cancellationToken);
        var problems = await connection.GetUsbDevicesWithErrorAsync(cancellationToken);

        DataSourceResult[] sources =
        [
            new() { Name = QueuesSource, Status = queues.Status, Detail = queues.Detail },
            new() { Name = DevicesSource, Status = devices.Status, Detail = devices.Detail },
            new() { Name = ProblemsSource, Status = problems.Status, Detail = problems.Detail }
        ];
        string[] limitations =
        [
            "O ID do Windows (USBPRINT) vem cortado em 20 caracteres; o modelo pode estar incompleto.",
            "Não identificar o modelo não quer dizer que a impressora está com defeito."
        ];

        if (!queues.IsConsulted || !devices.IsConsulted)
        {
            var why = !queues.IsConsulted ? CheckProgress.Describe(queues.Status) : CheckProgress.Describe(devices.Status);
            return new CheckResult<UsbIdentificationFacts>
            {
                Verdict = CheckVerdict.NotEvaluable,
                Summary = $"Não foi possível ler as filas e os dispositivos USB ({why}); o modelo não foi identificado.",
                Facts = new UsbIdentificationFacts([], [], []), Sources = sources, Limitations = limitations
            };
        }

        var printers = queues.Items
            .Select(q => UsbPrinterIdentifier.Identify(q, devices.Items, _table))
            .OfType<PrinterIdentification>().ToList();
        // Se a leitura dos USB com erro falhou, o que se sabe é só o que há; a fonte aparece na lista com o motivo.
        var withoutDriver = problems.IsConsulted ? problems.Items.Where(p => p.LooksLikePrinter).ToList() : [];
        // Saudáveis, mas sem fila nenhuma (ex.: a Argox do ensaio): driver genérico ligou, falta o do fabricante.
        var orphans = UsbPrinterIdentifier.IdentifyOrphans(queues.Items, devices.Items, _table);

        var evidence = new List<Evidence>();
        var findings = new List<Finding>();
        var recommendations = new List<Recommendation>();

        foreach (var p in printers)
        {
            var evidenceId = $"id-ev-{evidence.Count + 1}";
            evidence.Add(new Evidence { Id = evidenceId, Source = DevicesSource, Description = p.Describe() });
            CheckProgress.Say(progress, p.Describe());
            if (!p.QueueDisagrees) continue;

            var findingId = $"id-f-{findings.Count + 1}";
            findings.Add(new Finding
            {
                Id = findingId, Title = $"A fila '{p.PrinterName}' e o USB mostram modelos diferentes",
                Description = $"O USB mostra \"{p.ModelText}\" e a fila usa o driver '{p.QueueDriver}'.",
                Severity = Severity.Medium, Confidence = Confidence.Probable, EvidenceIds = [evidenceId]
            });
            recommendations.Add(new Recommendation
            {
                FindingId = findingId,
                Text = $"Confira se o driver de '{p.PrinterName}' é o do modelo que está conectado."
            });
        }

        foreach (var d in withoutDriver)
        {
            var evidenceId = $"id-ev-{evidence.Count + 1}";
            var ids = d.Vid is null || d.Pid is null ? "VID/PID não lido" : $"VID_{d.Vid}&PID_{d.Pid}";
            var meaning = DeviceErrorCodes.Describe(d.ErrorCode);
            evidence.Add(new Evidence
            {
                Id = evidenceId, Source = ProblemsSource,
                Description = $"Dispositivo USB de impressora '{d.Name}' ({ids}) conectado com código {d.ErrorCode}: {meaning}."
            });
            var findingId = $"id-f-{findings.Count + 1}";
            findings.Add(new Finding
            {
                Id = findingId, Title = $"Impressora USB conectada com problema: {d.Name}",
                Description = $"O Windows reporta o código {d.ErrorCode}: {meaning}.",
                Severity = Severity.High, Confidence = Confidence.Confirmed, EvidenceIds = [evidenceId]
            });
            recommendations.Add(new Recommendation
            {
                FindingId = findingId,
                Text = d.ErrorCode == 28
                    ? "Instale o driver do modelo (o Automaxion ainda não instala drivers)."
                    : $"Abra o Gerenciador de Dispositivos e verifique '{d.Name}' (código {d.ErrorCode})."
            });
        }

        foreach (var o in orphans)
        {
            var evidenceId = $"id-ev-{evidence.Count + 1}";
            var model = o.Identified ? $"modelo \"{o.ModelText}\" ({o.SourceLabel})" : "modelo não identificado";
            evidence.Add(new Evidence
            {
                Id = evidenceId, Source = DevicesSource,
                Description = $"Impressora USB sem fila instalada na porta {o.PortName}: {model}."
            });
            var findingId = $"id-f-{findings.Count + 1}";
            findings.Add(new Finding
            {
                Id = findingId,
                Title = o.Identified ? $"Impressora identificada sem fila instalada: {o.ModelText}" : "Impressora USB sem fila instalada",
                Description = o.Identified
                    ? $"O Windows reconhece o equipamento pela porta {o.PortName} ({o.SourceLabel}), mas não existe fila instalada para ele."
                    : $"Há um equipamento USB de impressora na porta {o.PortName}, sem fila instalada; não consegui identificar o modelo pelo USB.",
                Severity = Severity.High, Confidence = o.Identified ? Confidence.Confirmed : Confidence.Probable,
                EvidenceIds = [evidenceId]
            });
            recommendations.Add(new Recommendation
            {
                FindingId = findingId,
                Text = o.Identified
                    ? $"Instale o driver/fila do modelo {o.ModelText} (o Automaxion instala sozinho quando há pacote disponível para o modelo)."
                    : "Identifique o modelo pelo Gerenciador de Dispositivos e instale o driver do fabricante correspondente."
            });
        }

        // Só diz o que há: "0 de 0 impressora(s)" não ajuda ninguém quando o único achado é uma impressora sem driver.
        var disagree = printers.Count(p => p.QueueDisagrees);
        var parts = new List<string>();
        if (printers.Count > 0)
            parts.Add($"{printers.Count(p => p.Status == IdentificationStatus.Identified)} de {printers.Count} impressora(s) com modelo identificado");
        if (withoutDriver.Count > 0) parts.Add($"{withoutDriver.Count} impressora(s) USB conectada(s) sem driver ou com erro");
        if (orphans.Count > 0) parts.Add($"{orphans.Count} impressora(s) USB sem fila instalada");
        if (disagree > 0) parts.Add($"{disagree} com a fila diferente do USB");
        var summary = parts.Count == 0 ? "Nenhuma impressora USB para identificar." : string.Join("; ", parts) + ".";

        return new CheckResult<UsbIdentificationFacts>
        {
            Verdict = withoutDriver.Count > 0 || orphans.Count > 0 ? CheckVerdict.Problem : CheckVerdict.Healthy,
            Summary = summary, Facts = new UsbIdentificationFacts(printers, withoutDriver, orphans),
            Findings = findings, Evidence = evidence, Sources = sources, Limitations = limitations, Recommendations = recommendations
        };
    }

    /// <summary>
    /// Junta o resultado da identificação ao da verificação "Dispositivo" (a etapa 4 de 7 continua uma só na tela).
    /// O veredito só sobe para Problem; o USB de impressora sem driver entra nos fatos como dispositivo com erro, e o
    /// <c>CauseAnalyzer</c> o trata como já trata os outros (código 28: drivers não instalados). Os órfãos (saudáveis,
    /// sem fila) NÃO entram nos fatos de dispositivo com erro — não são um erro; o <c>CauseAnalyzer</c> os lê direto
    /// de <see cref="UsbIdentificationFacts.Orphans"/> (via <c>PrintingSnapshot.Identification</c>) para a causa
    /// <c>ImpressoraNaoInstalada</c>. Os achados e evidências deles, porém, já chegam mesclados abaixo.
    /// </summary>
    public static CheckResult<IReadOnlyList<PrintDeviceInfo>> MergeInto(
        CheckResult<IReadOnlyList<PrintDeviceInfo>> device, CheckResult<UsbIdentificationFacts> identification)
    {
        // Sem nada a dizer, a verificação fica como era. Mas uma leitura que FALHOU precisa aparecer: sumir com ela faria
        // parecer que não há impressora USB, e ausência de leitura não é ausência de impressora.
        var facts = identification.Facts ?? new UsbIdentificationFacts([], [], []);
        var failed = identification.Verdict == CheckVerdict.NotEvaluable;
        if (!failed && facts.Printers.Count == 0 && facts.ProblemDevices.Count == 0 && facts.Orphans.Count == 0) return device;

        var known = device.Facts ?? [];
        var extra = facts.ProblemDevices
            .Select(d => new PrintDeviceInfo(d.Name, $@"USB\VID_{d.Vid}&PID_{d.Pid}", d.ErrorCode))
            .Where(x => known.All(k => !string.Equals(k.DeviceId, x.DeviceId, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        return device with
        {
            Verdict = identification.Verdict == CheckVerdict.Problem ? CheckVerdict.Problem : device.Verdict,
            Summary = device.Verdict == CheckVerdict.NotEvaluable && identification.Verdict == CheckVerdict.Problem
                ? identification.Summary   // "nada a avaliar" contradiria o achado
                : $"{device.Summary} {identification.Summary}",
            Facts = extra.Count == 0 ? device.Facts : [.. known, .. extra],
            Findings = [.. device.Findings, .. identification.Findings],
            Evidence = [.. device.Evidence, .. identification.Evidence],
            Sources = [.. device.Sources, .. identification.Sources],
            Limitations = [.. device.Limitations, .. identification.Limitations.Except(device.Limitations)],
            Recommendations = [.. device.Recommendations, .. identification.Recommendations]
        };
    }
}
