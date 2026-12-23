using System.ComponentModel;
using System.Runtime.InteropServices;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;

namespace AutomationPlatform.Platform.Windows.Elevation;

/// <summary>
/// As duas ordens que o executor dá ao spooler depois de instalar o pacote. Uma porta pequena e nomeada, para testar sem o
/// Windows. Nenhuma das duas apaga nada.
/// </summary>
public interface IPrintQueueSetup
{
    /// <summary>Põe o driver na lista do spooler, a partir do pacote JÁ instalado (e já conferido) no repositório de drivers.</summary>
    Task<ControlResult> RegisterDriverAsync(string driverName, CancellationToken cancellationToken);

    /// <summary>Cria uma fila local com este nome, driver e porta (o que o "Adicionar impressora" do Windows faz).</summary>
    Task<ControlResult> AddQueueAsync(string name, string driverName, string port, CancellationToken cancellationToken);
}

/// <summary>Quem criou a fila que ficou, ou por que nenhuma foi criada.</summary>
public enum QueueProvisioning
{
    /// <summary>O Windows criou sozinho (o normal: o Plug and Play cria a fila ao instalar o driver no aparelho).</summary>
    CreatedByWindows,
    /// <summary>A conferência deu "não encontrada" depois da espera, e o Automaxion criou.</summary>
    CreatedByAutomaxion,
    /// <summary>A conferência deu outra coisa (driver diferente, duplicada, não foi possível ler): nada foi criado nem apagado.</summary>
    LeftAlone,
    /// <summary>Era para criar, mas não deu (driver fora do spooler, nome ocupado ou o Windows recusou).</summary>
    NotCreated
}

public sealed record ProvisionResult(QueueProvisioning Outcome, Conference Final, string Detail);

/// <summary>
/// Depois do pnputil: espera alguns segundos pela fila que o Windows cria sozinho e só cria uma se a conferência disser
/// "não encontrada" (<see cref="QueueConference"/>), com o driver do catálogo e a porta que ELE MESMO detectou no
/// equipamento. Driver diferente, fila duplicada ou leitura que falha: não cria nem apaga nada.
/// </summary>
public sealed class QueueProvisioner(
    IPrintSystemProvider system, IPrinterConnectionProvider connection, IPrintQueueSetup setup,
    Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    /// <summary>No teste real a fila apareceu ~1 s depois de o pnputil começar e antes de ele terminar.</summary>
    public static readonly TimeSpan WaitForWindows = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(1);

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public async Task<ProvisionResult> ProvisionAsync(DriverModel model, CancellationToken ct)
    {
        var driver = model.Package!.QueueDriver;

        // 1. Espera pelo Windows. "Não foi possível ler" também espera: enquanto o aparelho reinicia ele some por instantes.
        var conference = await QueueConference.ReadAsync(system, connection, model, ct);
        for (var waited = TimeSpan.Zero;
             conference.Outcome is ConferenceOutcome.NotFound or ConferenceOutcome.Unreadable && waited < WaitForWindows;
             waited += PollEvery)
        {
            await _delay(PollEvery, ct);
            conference = await QueueConference.ReadAsync(system, connection, model, ct);
        }

        switch (conference.Outcome)
        {
            case ConferenceOutcome.Ready:
                return new(QueueProvisioning.CreatedByWindows, conference, $"O Windows criou a fila: {conference.Detail}");
            case not ConferenceOutcome.NotFound:
                return new(QueueProvisioning.LeftAlone, conference, $"Não criei nem apaguei nenhuma fila: {conference.Detail}");
        }

        // 2. "Não encontrada" depois da espera. O driver precisa estar no spooler para a fila existir.
        if (DriverRegistration.IsRegistered(await system.GetPrinterDriversAsync(ct), driver) != true)
        {
            var registered = await setup.RegisterDriverAsync(driver, ct);
            if (!registered.Succeeded || DriverRegistration.IsRegistered(await system.GetPrinterDriversAsync(ct), driver) != true)
                return new(QueueProvisioning.NotCreated, conference,
                    $"Não criei a fila: o driver '{driver}' não ficou registrado no spooler ({registered.Detail ?? "a leitura não confirmou"}).");
        }

        // 3. Nome livre e criação na porta detectada.
        var port = conference.Port!;
        var queues = await system.GetPrinterStatesAsync(ct);
        if (!queues.IsConsulted)
            return new(QueueProvisioning.NotCreated, conference, "Não criei a fila: não consegui ler as filas para escolher um nome livre.");
        if (QueueNaming.ForNewQueue(queues.Items, driver, port) is not { } name)
            return new(QueueProvisioning.NotCreated, conference, $"Não criei a fila: os nomes '{driver}' e '{driver} ({port})' já existem.");

        var created = await setup.AddQueueAsync(name, driver, port, ct);
        var after = await QueueConference.ReadAsync(system, connection, model, ct);
        if (!created.Succeeded)
            return new(QueueProvisioning.NotCreated, after, $"Não criei a fila '{name}': {created.Detail}");
        return after.Outcome == ConferenceOutcome.Ready
            ? new(QueueProvisioning.CreatedByAutomaxion, after, $"O Windows não criou a fila em {WaitForWindows.TotalSeconds:0} s; criei '{name}' na porta {port} com o driver '{driver}'.")
            : new(QueueProvisioning.NotCreated, after, $"Pedi a fila '{name}', mas a conferência depois diz: {after.Detail}");
    }
}

/// <summary>
/// A versão real, pelo spooler (winspool.drv): <c>InstallPrinterDriverFromPackage</c> (o driver sai do repositório de drivers,
/// onde o pnputil acabou de pôr o pacote assinado) e <c>AddPrinter</c> nível 2 (processador "winprint", dados "RAW", os
/// padrões do Windows). Só roda dentro do executor elevado.
/// </summary>
public sealed class WindowsPrintQueueSetup : IPrintQueueSetup
{
    public Task<ControlResult> RegisterDriverAsync(string driverName, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var hr = InstallPrinterDriverFromPackage(null, null, driverName, null, 0);
        return hr == 0
            ? new ControlResult(true)
            : new ControlResult(false, $"o Windows respondeu 0x{hr:X8} ({new Win32Exception(hr & 0xFFFF).Message.TrimEnd('.')})");
    }, cancellationToken);

    public Task<ControlResult> AddQueueAsync(string name, string driverName, string port, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var info = new PrinterInfo2
        {
            pPrinterName = name, pPortName = port, pDriverName = driverName, pPrintProcessor = "winprint", pDatatype = "RAW"
        };
        var handle = AddPrinter(null, 2, ref info);
        if (handle == IntPtr.Zero)
        {
            var code = Marshal.GetLastWin32Error();
            return new ControlResult(false, $"o Windows recusou (código {code}: {new Win32Exception(code).Message.TrimEnd('.')})", AccessDenied: code == 5);
        }
        ClosePrinter(handle);
        return new ControlResult(true);
    }, cancellationToken);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PrinterInfo2
    {
        public string? pServerName;
        public string? pPrinterName;
        public string? pShareName;
        public string? pPortName;
        public string? pDriverName;
        public string? pComment;
        public string? pLocation;
        public IntPtr pDevMode;
        public string? pSepFile;
        public string? pPrintProcessor;
        public string? pDatatype;
        public string? pParameters;
        public IntPtr pSecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint cJobs;
        public uint AveragePPM;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "AddPrinterW")]
    private static extern IntPtr AddPrinter(string? pName, uint level, ref PrinterInfo2 pPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, EntryPoint = "InstallPrinterDriverFromPackageW")]
    private static extern int InstallPrinterDriverFromPackage(string? pszServer, string? pszInfPath, string pszDriverName, string? pszEnvironment, uint dwFlags);
}
