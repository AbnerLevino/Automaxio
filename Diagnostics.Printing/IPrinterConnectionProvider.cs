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
}

/// <summary>Um dispositivo USB de impressão. Não carrega o identificador da instância: ele pode conter o número de série.</summary>
/// <param name="PortName">A porta a que o dispositivo está ligado (ex.: USB002); é por ela que a fila é encontrada.</param>
/// <param name="DisplayName">Nome amigável do dispositivo, como o Windows o mostra.</param>
/// <param name="IsPresent">true = o Windows o vê conectado agora; false = conhecido, mas desconectado.</param>
/// <param name="LastArrivalUtc">Última vez que foi conectado; null = o Windows não informou.</param>
/// <param name="LastRemovalUtc">Última vez que foi desconectado; null = o Windows não informou (ou nunca saiu).</param>
public sealed record UsbPrintDeviceInfo(
    string PortName, string DisplayName, bool IsPresent, DateTimeOffset? LastArrivalUtc, DateTimeOffset? LastRemovalUtc);
