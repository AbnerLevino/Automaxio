using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Diagnostics.Printing.Identification;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// Instala o driver de um modelo do catálogo (<see cref="DriverCatalog"/>) numa impressora USB que o Windows reconhece,
/// mas para a qual não existe fila (N2: exige administrador; não apaga nada). Uma instância por pacote; o id é o do pacote
/// (hoje só <see cref="PrinterActionIds.InstallArgoxDriver"/>).
/// <para>Quem instala de fato é o executor elevado: ele monta o caminho do pacote sozinho (pasta protegida do Automaxion),
/// confere a assinatura do .cat e roda o pnputil. Esta ação só confere a condição antes, pede ao executor e depois LÊ de
/// novo, pela mesma identificação USB do diagnóstico: "resolvido" só sai se o Windows mostra uma fila ligada ao
/// equipamento com o driver do pacote.</para>
/// </summary>
public sealed class InstallDriverAction(
    DriverModel model, IPrintSystemProvider system, IPrinterConnectionProvider connection, IElevatedExecutor executor,
    UsbIdentityTable? table = null) : IRemediationAction
{
    private readonly DriverPackage _package = model.Package
        ?? throw new ArgumentException($"O modelo '{model.Id}' não tem pacote de driver no catálogo.", nameof(model));

    public string Id => _package.ActionId;
    public string DisplayName => $"Instalar o driver da {model.DisplayName}";
    public ActionLevel Level => ActionLevel.N2;

    public string DescribeForConfirmation(ActionTarget target) =>
        $"A impressora {model.DisplayName} está conectada, mas o Windows não tem o driver dela, então não existe fila para imprimir. " +
        $"Posso instalar o driver oficial ({_package.Provider}, versão {_package.Version})? Vou pedir a aprovação de um administrador " +
        "e conferir a assinatura do pacote antes de instalar. Nada será apagado.";

    public async Task<PreconditionResult> CheckPreconditionAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        var read = await ReadAsync(cancellationToken);
        if (read.Facts is not { } facts) return PreconditionResult.Not(read.Problem!);

        if (facts.Orphans.Any(IsThisModel)) return PreconditionResult.Ok;
        return facts.Printers.FirstOrDefault(IsThisModel) is { } queue
            ? PreconditionResult.Not($"a {model.DisplayName} já tem fila instalada ('{queue.PrinterName}').")
            : PreconditionResult.Not($"não encontrei a {model.DisplayName} conectada sem driver.");
    }

    public Task<ExecutionResult> ExecuteAsync(ActionTarget target, CancellationToken cancellationToken) =>
        executor.RunAsync(Id, target, cancellationToken);

    public async Task<VerificationResult> VerifyAsync(ActionTarget target, CancellationToken cancellationToken)
    {
        var read = await ReadAsync(cancellationToken);
        if (read.Facts is not { } facts) return new VerificationResult(VerificationOutcome.Inconclusive, read.Problem!);

        // A fila nova aparece ligada ao mesmo equipamento (pela porta); o driver dela tem de ser o do pacote.
        if (facts.Printers.FirstOrDefault(IsThisModel) is { } queue)
            return string.Equals(queue.QueueDriver, _package.QueueDriver, StringComparison.OrdinalIgnoreCase)
                ? new VerificationResult(VerificationOutcome.Resolved,
                    $"a fila '{queue.PrinterName}' foi criada na porta {queue.PortName} com o driver '{queue.QueueDriver}'.")
                : new VerificationResult(VerificationOutcome.NotResolved,
                    $"existe a fila '{queue.PrinterName}', mas ela usa o driver '{queue.QueueDriver ?? "não informado"}', não o '{_package.QueueDriver}'.");

        if (facts.Orphans.Any(IsThisModel))
            return new VerificationResult(VerificationOutcome.NotResolved,
                $"a {model.DisplayName} continua sem fila instalada: o Windows não criou a fila depois da instalação.");

        return new VerificationResult(VerificationOutcome.Inconclusive,
            $"a {model.DisplayName} não aparece mais conectada, então não dá para conferir se a fila foi criada.");
    }

    private bool IsThisModel(OrphanUsbDevice device) => device.Identified && model.Matches(device.ModelText, device.CatalogId);

    private bool IsThisModel(PrinterIdentification printer) =>
        printer is { Status: IdentificationStatus.Identified, Source: not IdentificationSource.QueueDriver }
        && model.Matches(printer.ModelText, printer.CatalogId);

    private async Task<(UsbIdentificationFacts? Facts, string? Problem)> ReadAsync(CancellationToken ct)
    {
        var result = await new PrinterIdentificationCheck(system, connection, table).RunAsync(new NoProgress(), ct);
        return result.Verdict == CheckVerdict.NotEvaluable || result.Facts is null
            ? (null, $"não foi possível ler as impressoras e os dispositivos USB ({result.Summary}).")
            : (result.Facts, null);
    }

    private sealed class NoProgress : IProgress<DiagnosticProgress>
    {
        public void Report(DiagnosticProgress value) { }
    }
}
