using AutomationPlatform.Contracts;

namespace AutomationPlatform.Diagnostics.Printing;

/// <summary>
/// Fonte de dados da conexão das impressoras: o que o Windows sabe sobre o EQUIPAMENTO, e não só sobre a fila.
/// A implementação real fica em Platform.Windows; os testes usam uma versão falsa. Só leitura. Falhas esperadas viram
/// <see cref="SourceResult{T}"/>, não exceção.
/// </summary>
public interface IPrinterConnectionProvider
{
    /// <summary>
    /// Os dispositivos USB de impressão que o Windows conhece, <b>presentes ou não</b> (o WMI só devolve os presentes,
    /// por isso um USB desconectado some dele). Cada um já traz a porta (USB001, USB002...) a que está ligado.
    /// </summary>
    Task<SourceResult<UsbPrintDeviceInfo>> GetUsbPrintDevicesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Dispositivos USB <b>presentes</b> que o Windows aponta com erro (código diferente de 0). É onde aparece a impressora
    /// conectada SEM driver: ela não vira um dispositivo de impressão (USBPRINT), fica como "dispositivo desconhecido".
    /// </summary>
    Task<SourceResult<UsbProblemDeviceInfo>> GetUsbDevicesWithErrorAsync(CancellationToken cancellationToken);
}

/// <summary>Um dispositivo USB de impressão. Não carrega o identificador da instância: ele pode conter o número de série.</summary>
/// <param name="PortName">A porta a que o dispositivo está ligado (ex.: USB002); é por ela que a fila é encontrada.</param>
/// <param name="DisplayName">Nome amigável do dispositivo, como o Windows o mostra.</param>
/// <param name="IsPresent">true = o Windows o vê conectado agora; false = conhecido, mas desconectado.</param>
/// <param name="LastArrivalUtc">Última vez que foi conectado; null = o Windows não informou.</param>
/// <param name="LastRemovalUtc">Última vez que foi desconectado; null = o Windows não informou (ou nunca saiu).</param>
/// <param name="ErrorCode">Código do Gerenciador de Dispositivos (0 = sem problema, 45 = não conectado); null = não informado.</param>
/// <param name="HardwareIds">IDs de hardware (o primeiro, USBPRINT\..., o Windows monta a partir do ID IEEE 1284 que a impressora envia).</param>
/// <param name="CompatibleIds">IDs compatíveis.</param>
/// <param name="UsbVid">Vendor ID (4 hex) do dispositivo USB "pai"; null = não foi possível ler.</param>
/// <param name="UsbPid">Product ID (4 hex) do dispositivo USB "pai"; null = não foi possível ler.</param>
public sealed record UsbPrintDeviceInfo(
    string PortName, string DisplayName, bool IsPresent, DateTimeOffset? LastArrivalUtc, DateTimeOffset? LastRemovalUtc,
    int? ErrorCode = null, IReadOnlyList<string>? HardwareIds = null, IReadOnlyList<string>? CompatibleIds = null,
    string? UsbVid = null, string? UsbPid = null);

/// <summary>Um dispositivo USB presente com erro. Sem o identificador da instância (pode conter o número de série).</summary>
/// <param name="LooksLikePrinter">true = os IDs dizem que é da classe USB 07 (impressora).</param>
public sealed record UsbProblemDeviceInfo(string Name, string? Vid, string? Pid, int ErrorCode, bool LooksLikePrinter);
