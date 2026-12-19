using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using AutomationPlatform.Diagnostics.Printing.Sharing;
using Microsoft.Win32;

namespace AutomationPlatform.Platform.Windows.Sharing;

/// <summary>A sondagem real: somente leitura. <b>Ainda não foi exercitada em uma máquina real.</b></summary>
public sealed class WindowsNetworkProbe : INetworkProbe
{
    private const int NetSetupDomainName = 3;
    private const int DeviceJoin = 1;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public bool? IsDomainJoined()
    {
        var code = NetGetJoinInformation(null, out var name, out var status);
        if (code != 0) return null;
        _ = NetApiBufferFree(name);
        if (status == NetSetupDomainName) return true;

        // Entrada no Microsoft Entra ID não aparece no NetGetJoinInformation.
        if (NetGetAadJoinInformation(null, out var info) != 0 || info == IntPtr.Zero) return false;
        var type = Marshal.ReadInt32(info);
        NetFreeAadJoinInformation(info);
        return type == DeviceJoin;
    }

    public WindowsInfo Windows()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return new WindowsInfo(Environment.OSVersion.Version.Build, key?.GetValue("EditionID") as string ?? "");
    }

    public bool IsNotebook() => GetSystemPowerStatus(out var power) && power.BatteryFlag is not (128 or 255);   // 128 = sem bateria

    public async Task<bool> NameResolvesAsync(string host, CancellationToken cancellationToken)
    {
        try { return (await Dns.GetHostAddressesAsync(host, cancellationToken).WaitAsync(Timeout, cancellationToken)).Length > 0; }
        catch (Exception ex) when (ex is SocketException or TimeoutException or ArgumentException) { return false; }
    }

    public async Task<bool> PortOpenAsync(string host, int port, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try { await client.ConnectAsync(host, port, timeout.Token); return true; }
        catch (SocketException) { return false; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetGetJoinInformation(string? server, out IntPtr name, out int status);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetGetAadJoinInformation(string? tenantId, out IntPtr joinInfo);

    [DllImport("netapi32.dll")]
    private static extern void NetFreeAadJoinInformation(IntPtr joinInfo);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);
}
