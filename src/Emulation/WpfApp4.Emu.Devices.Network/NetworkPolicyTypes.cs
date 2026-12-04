namespace WpfApp4.Emu.Devices.Network;

/// <summary>Why the gate (or a backend) refused something. Counted per reason and logged in summaries, never with packet contents.</summary>
public enum DenyReason
{
    NoConsent,
    Local,
    Private,
    Special,
    Port,
    TcpLimit,
    UdpLimit,
    Rate,
    Bandwidth,
    Icmp,
    Dns,
    Ipv6,
    Malformed,
}

/// <summary>
/// Limits and exceptions of the host network policy (docs/emulation/network-security-review.md section 5). The two <c>Allow*</c> flags come only from the
/// settings file or the environment (<c>Network:AllowLocalTargets</c>, <c>Network:AllowPrivateTargets</c>); the panel and MCP cannot set them.
/// </summary>
public sealed record NetworkOptions
{
    /// <summary>Ports a guest may not reach (SMTP, RPC/NetBIOS/SMB, RDP, WinRM). 22 and 23 are allowed.</summary>
    public static readonly int[] DefaultBlockedPorts = [25, 135, 136, 137, 138, 139, 445, 3389, 5985, 5986];

    public bool AllowLocalTargets { get; init; }

    public bool AllowPrivateTargets { get; init; }

    public IReadOnlyList<int> BlockedPorts { get; init; } = DefaultBlockedPorts;

    public int MaxTcpConnections { get; init; } = 64;

    public int MaxUdpFlows { get; init; } = 128;

    public int MaxNewConnectionsPerSecond { get; init; } = 8;

    /// <summary>Both directions together; 500 000 B/s is 4 Mb/s.</summary>
    public int MaxBytesPerSecond { get; init; } = 500_000;

    public int MaxIcmpPerSecond { get; init; } = 1;

    public int MaxDnsQueriesPerSecond { get; init; } = 10;

    public int TcpIdleSeconds { get; init; } = 300;

    public int UdpIdleSeconds { get; init; } = 30;

    public int ConnectTimeoutMs { get; init; } = 10_000;
}

/// <summary>Where the gate and the backends report what they do. The module turns these calls into <c>[LoggerMessage]</c> lines; the emulation layer has no logger.</summary>
public interface INetworkAudit
{
    void ConsentChanged(string backend, bool granted);

    /// <summary>A new outgoing connection or flow (protocol <c>tcp</c>, <c>udp</c>, <c>icmp</c>), address after name resolution.</summary>
    void ConnectionOpened(string protocol, string address, int port);

    /// <summary>A refusal; at most one call per reason every 10 s, <paramref name="suppressed"/> counts the ones in between.</summary>
    void Denied(DenyReason reason, string protocol, long suppressed);

    void Notice(string message);
}

public sealed class NullNetworkAudit : INetworkAudit
{
    public static NullNetworkAudit Instance { get; } = new();

    public void ConsentChanged(string backend, bool granted)
    {
    }

    public void ConnectionOpened(string protocol, string address, int port)
    {
    }

    public void Denied(DenyReason reason, string protocol, long suppressed)
    {
    }

    public void Notice(string message)
    {
    }
}

/// <summary>The user's "Allow network connections" choice for one machine copy. Off at birth; only the panel sets it.</summary>
public sealed class NetworkConsent
{
    private int _granted;

    public bool Granted => Volatile.Read(ref _granted) != 0;

    public event Action<bool>? Changed;

    public void Set(bool granted)
    {
        if (Interlocked.Exchange(ref _granted, granted ? 1 : 0) != (granted ? 1 : 0))
        {
            Changed?.Invoke(granted);
        }
    }
}

/// <summary>Read-only picture of what a backend did, for the panel and the MCP.</summary>
public sealed record NetworkCounters(long OpenTcp, long OpenUdp, long TotalConnections, long BytesOut, long BytesIn, long DeniedTotal,
    IReadOnlyDictionary<DenyReason, long> DeniedByReason, long ParserErrors);
