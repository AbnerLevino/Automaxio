using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing;

/// <param name="IsVirtual">true = fila virtual (PDF, XPS...), que não leva a um equipamento.</param>
/// <param name="DriverName">Nome do driver da fila; null = o Windows não informou.</param>
/// <param name="DriverVersion">Versão do pacote do driver; null = não foi possível ler.</param>
public sealed record PrinterDriverFacts(string PrinterName, bool IsVirtual, string? DriverName, string? DriverVersion, string? Manufacturer);

/// <summary>
/// Lê o driver de cada fila: nome, versão do pacote e fabricante. Só lê, e NÃO julga: dizer se o driver é o
/// homologado é trabalho do painel do suporte, que tem o catálogo de modelos. Por isso esta verificação nunca
/// aponta problema; driver ausente continua sendo o erro de dispositivo (código 28) da verificação de dispositivos.
/// </summary>
public sealed class DriverCheck(IPrintSystemProvider provider) : ICheck<IReadOnlyList<PrinterDriverFacts>>
{
    public const string CheckId = "printing.driver";
    private const string PrintersSource = "Filas de impressão (WMI Win32_Printer)";
    private const string DriversSource = "Drivers de impressão (WMI MSFT_PrinterDriver)";

    public string Id => CheckId;
    public string DisplayName => "Driver de impressão";

    public async Task<CheckResult<IReadOnlyList<PrinterDriverFacts>>> RunAsync(IProgress<DiagnosticProgress> progress, CancellationToken cancellationToken)
    {
        CheckProgress.Say(progress, "Vou ver qual driver cada impressora usa e em que versão.");
        var printers = await provider.GetPrinterStatesAsync(cancellationToken);
        var drivers = await provider.GetPrinterDriversAsync(cancellationToken);

        DataSourceResult[] sources =
        [
            new() { Name = PrintersSource, Status = printers.Status, Detail = printers.Detail },
            new() { Name = DriversSource, Status = drivers.Status, Detail = drivers.Detail }
        ];
        var limitations = new List<string>
        {
            "Esta verificação só lê o driver; a comparação com a versão homologada de cada modelo é feita no painel do suporte."
        };

        if (!printers.IsConsulted)
        {
            CheckProgress.Say(progress, $"Não consegui consultar as filas ({CheckProgress.Describe(printers.Status)}), então não sei os drivers.");
            return new CheckResult<IReadOnlyList<PrinterDriverFacts>>
            {
                Verdict = CheckVerdict.NotEvaluable,
                Summary = "Não foi possível consultar as filas de impressão; os drivers não foram lidos.",
                Sources = sources, Limitations = limitations
            };
        }
        if (!drivers.IsConsulted)
            limitations.Add("Não foi possível ler os pacotes de driver: os nomes vieram das filas, mas as versões ficaram em branco.");

        var facts = printers.Items.Select(p =>
        {
            var package = p.DriverName is null ? null : PackageOf(p.DriverName, drivers.Items);
            return new PrinterDriverFacts(p.Name, PrinterClassifier.IsVirtualPort(p.PortName), p.DriverName, package?.Version, package?.Manufacturer);
        }).ToList();

        var physical = facts.Where(f => !f.IsVirtual).ToList();
        var evidence = physical.Select((f, i) => new Evidence
        {
            Id = $"ev-{i + 1}",
            Source = f.DriverVersion is null ? PrintersSource : DriversSource,
            Description = Describe(f)
        }).ToList();

        foreach (var f in physical) CheckProgress.Say(progress, Describe(f));
        var summary = physical.Count == 0
            ? "Nenhuma impressora física instalada: não há driver de equipamento para ler."
            : $"Driver lido de {physical.Count} impressora(s) física(s).";
        if (physical.Count == 0) CheckProgress.Say(progress, summary);

        return new CheckResult<IReadOnlyList<PrinterDriverFacts>>
        {
            Verdict = CheckVerdict.Healthy,
            Summary = summary,
            Facts = facts, Evidence = evidence, Sources = sources, Limitations = limitations
        };
    }

    private static string Describe(PrinterDriverFacts f) =>
        f.DriverName is null
            ? $"'{f.PrinterName}': o Windows não informou o driver."
            : $"'{f.PrinterName}': driver '{f.DriverName}'" +
              (f.DriverVersion is null ? ", versão não lida" : $", versão {f.DriverVersion}") +
              (f.Manufacturer is null ? "." : $" ({f.Manufacturer}).");

    /// <summary>
    /// O pacote do driver com aquele nome. O mesmo driver pode estar instalado para mais de uma plataforma
    /// (x64 e x86): fica o de 64 bits, que é o que uma fila de um Windows de 64 bits usa.
    /// </summary>
    private static PrinterDriverInfo? PackageOf(string driverName, IReadOnlyList<PrinterDriverInfo> packages)
    {
        var same = packages.Where(d => string.Equals(d.Name, driverName, StringComparison.OrdinalIgnoreCase)).ToList();
        return same.FirstOrDefault(d => d.Environment?.Contains("x64", StringComparison.OrdinalIgnoreCase) == true) ?? same.FirstOrDefault();
    }
}
