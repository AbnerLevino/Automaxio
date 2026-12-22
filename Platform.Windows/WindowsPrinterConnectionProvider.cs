using System.ComponentModel;
using System.Runtime.InteropServices;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using Microsoft.Win32;

namespace AutomationPlatform.Platform.Windows;

/// <summary>
/// Lê, só para consulta, os dispositivos USB de impressão que o Windows conhece, presentes ou não. O WMI não serve aqui
/// (<c>Win32_PnPEntity</c> só devolve os presentes); a lista completa vem da API de dispositivos (SetupAPI), e a ligação
/// com a fila vem do registro (<c>Enum\USBPRINT\...\Device Parameters\PortName</c>), a mesma porta que a fila informa.
/// Nunca escreve nada e não devolve o identificador da instância (pode conter o número de série).
/// <para>Ainda NÃO verificado com a impressora conectada: a sonda de leitura só viu o caso "ausente".</para>
/// </summary>
public sealed class WindowsPrinterConnectionProvider : IPrinterConnectionProvider
{
    private const string Enumerator = "USBPRINT";
    private const string EnumKey = @"SYSTEM\CurrentControlSet\Enum\";

    public Task<SourceResult<UsbPrintDeviceInfo>> GetUsbPrintDevicesAsync(CancellationToken cancellationToken) =>
        Task.Run(() => Read(cancellationToken), cancellationToken);

    private static SourceResult<UsbPrintDeviceInfo> Read(CancellationToken ct)
    {
        // Sem DIGCF_PRESENT: é isso que faz aparecerem também os dispositivos que não estão conectados agora.
        var set = SetupDiGetClassDevsW(IntPtr.Zero, Enumerator, IntPtr.Zero, DigcfAllClasses);
        if (set == InvalidHandle)
            return SourceResult<UsbPrintDeviceInfo>.Fail(SourceStatus.Unavailable, new Win32Exception(Marshal.GetLastWin32Error()).Message);

        try
        {
            var devices = new List<UsbPrintDeviceInfo>();
            for (uint index = 0; ; index++)
            {
                ct.ThrowIfCancellationRequested();
                var data = new DeviceInfoData { Size = (uint)Marshal.SizeOf<DeviceInfoData>() };
                if (!SetupDiEnumDeviceInfo(set, index, ref data)) break;   // acabou a lista (ERROR_NO_MORE_ITEMS)

                // O que não dá para ler fica de fora: melhor não aparecer do que aparecer com um fato inventado.
                if (ReadBool(set, ref data, PresentKey) is not { } present) continue;
                if (PortOf(set, ref data) is not { } port) continue;

                // O dispositivo USB "pai" do nó de impressão é onde ficam o VID e o PID.
                var (vid, pid) = UsbIdsOf(ReadString(set, ref data, ParentKey));
                devices.Add(new UsbPrintDeviceInfo(
                    port, ReadString(set, ref data, FriendlyNameKey) ?? ReadString(set, ref data, DescriptionKey) ?? port,
                    present, ReadDate(set, ref data, LastArrivalKey), ReadDate(set, ref data, LastRemovalKey),
                    ReadUInt(set, ref data, ProblemCodeKey) is { } code ? (int)code : null,
                    ReadStrings(set, ref data, HardwareIdsKey), ReadStrings(set, ref data, CompatibleIdsKey), vid, pid));
            }
            return SourceResult<UsbPrintDeviceInfo>.Ok(devices);
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    public Task<SourceResult<UsbProblemDeviceInfo>> GetUsbDevicesWithErrorAsync(CancellationToken cancellationToken) =>
        Task.Run(() => ReadUsbWithError(cancellationToken), cancellationToken);

    /// <summary>
    /// Os dispositivos USB presentes com código de erro. É onde cai a impressora conectada sem driver: sem driver ela não
    /// vira USBPRINT. O VID/PID sai do id da instância (o número de série, que vem depois, nunca é guardado).
    /// </summary>
    private static SourceResult<UsbProblemDeviceInfo> ReadUsbWithError(CancellationToken ct)
    {
        var set = SetupDiGetClassDevsW(IntPtr.Zero, "USB", IntPtr.Zero, DigcfAllClasses | DigcfPresent);
        if (set == InvalidHandle)
            return SourceResult<UsbProblemDeviceInfo>.Fail(SourceStatus.Unavailable, new Win32Exception(Marshal.GetLastWin32Error()).Message);

        try
        {
            var found = new List<UsbProblemDeviceInfo>();
            for (uint index = 0; ; index++)
            {
                ct.ThrowIfCancellationRequested();
                var data = new DeviceInfoData { Size = (uint)Marshal.SizeOf<DeviceInfoData>() };
                if (!SetupDiEnumDeviceInfo(set, index, ref data)) break;

                if (ReadUInt(set, ref data, ProblemCodeKey) is not { } code || code == 0) continue;
                var (vid, pid) = UsbIdsOf(InstanceIdOf(set, ref data));
                var ids = ReadStrings(set, ref data, HardwareIdsKey).Concat(ReadStrings(set, ref data, CompatibleIdsKey));
                found.Add(new UsbProblemDeviceInfo(
                    ReadString(set, ref data, FriendlyNameKey) ?? ReadString(set, ref data, DescriptionKey) ?? "Dispositivo USB",
                    vid, pid, (int)code, ids.Any(i => i.Contains("Class_07", StringComparison.OrdinalIgnoreCase))));
            }
            return SourceResult<UsbProblemDeviceInfo>.Ok(found);
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    private static string? InstanceIdOf(IntPtr set, ref DeviceInfoData data)
    {
        var id = new char[512];
        if (!SetupDiGetDeviceInstanceIdW(set, ref data, id, (uint)id.Length, out var length)) return null;
        return new string(id, 0, (int)length).TrimEnd('\0');
    }

    /// <summary>VID e PID (4 hexadecimais cada) de um id como <c>USB\VID_1664&amp;PID_019A\...</c>; nada além disso é lido.</summary>
    private static (string? Vid, string? Pid) UsbIdsOf(string? instanceId) =>
        instanceId is not null && UsbIds.Match(instanceId) is { Success: true } m
            ? (m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value.ToUpperInvariant())
            : (null, null);

    private static readonly System.Text.RegularExpressions.Regex UsbIds =
        new("VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static uint? ReadUInt(IntPtr set, ref DeviceInfoData data, DevPropKey key) =>
        Read(set, ref data, key, 4) is { } bytes ? BitConverter.ToUInt32(bytes, 0) : null;

    /// <summary>Propriedade de várias linhas (IDs de hardware): o Windows devolve os textos separados por caractere nulo.</summary>
    private static IReadOnlyList<string> ReadStrings(IntPtr set, ref DeviceInfoData data, DevPropKey key)
    {
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out _, null, 0, out var needed, 0) && needed == 0) return [];
        var buffer = new byte[needed];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out _, buffer, needed, out _, 0)) return [];
        return System.Text.Encoding.Unicode.GetString(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>A porta (USB001...) gravada pelo Windows nos parâmetros do dispositivo; null = não achou.</summary>
    private static string? PortOf(IntPtr set, ref DeviceInfoData data)
    {
        if (InstanceIdOf(set, ref data) is not { } instanceId) return null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(EnumKey + instanceId + @"\Device Parameters");
            return key?.GetValue("PortName") as string is { Length: > 0 } port ? port : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool? ReadBool(IntPtr set, ref DeviceInfoData data, DevPropKey key) =>
        Read(set, ref data, key, 1) is { } bytes ? bytes[0] != 0 : null;

    private static DateTimeOffset? ReadDate(IntPtr set, ref DeviceInfoData data, DevPropKey key)
    {
        if (Read(set, ref data, key, 8) is not { } bytes) return null;
        var fileTime = BitConverter.ToInt64(bytes, 0);
        return fileTime <= 0 ? null : new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime));
    }

    private static string? ReadString(IntPtr set, ref DeviceInfoData data, DevPropKey key)
    {
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out _, null, 0, out var needed, 0) && needed == 0) return null;
        var buffer = new byte[needed];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out _, buffer, needed, out _, 0)) return null;
        return System.Text.Encoding.Unicode.GetString(buffer).TrimEnd('\0');
    }

    private static byte[]? Read(IntPtr set, ref DeviceInfoData data, DevPropKey key, uint size)
    {
        var buffer = new byte[size];
        return SetupDiGetDevicePropertyW(set, ref data, ref key, out _, buffer, size, out _, 0) ? buffer : null;
    }

    // ---- API do Windows (SetupAPI) ----

    private static readonly IntPtr InvalidHandle = new(-1);
    private const uint DigcfAllClasses = 0x00000004;
    private const uint DigcfPresent = 0x00000002;

    // Chaves das propriedades (devpkey.h): presente agora, datas, nome.
    private static readonly DevPropKey PresentKey = new(new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), 5);
    private static readonly DevPropKey LastArrivalKey = new(new Guid("83da6326-97a6-4088-9453-a1923f573b29"), 102);
    private static readonly DevPropKey LastRemovalKey = new(new Guid("83da6326-97a6-4088-9453-a1923f573b29"), 103);
    private static readonly DevPropKey FriendlyNameKey = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    private static readonly DevPropKey DescriptionKey = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 2);
    private static readonly DevPropKey HardwareIdsKey = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 3);
    private static readonly DevPropKey CompatibleIdsKey = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 4);
    private static readonly DevPropKey ProblemCodeKey = new(new Guid("4340a6c5-93fa-4706-972c-7b648008a5a7"), 3);
    private static readonly DevPropKey ParentKey = new(new Guid("4340a6c5-93fa-4706-972c-7b648008a5a7"), 8);

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoData
    {
        public uint Size;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct DevPropKey(Guid fmtid, uint pid)
    {
        public readonly Guid Fmtid = fmtid;
        public readonly uint Pid = pid;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string enumerator, IntPtr parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref DeviceInfoData data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref DeviceInfoData data, [Out] char[] id, uint size, out uint required);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDevicePropertyW(
        IntPtr set, ref DeviceInfoData data, ref DevPropKey key, out uint type, byte[]? buffer, uint size, out uint required, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
}
