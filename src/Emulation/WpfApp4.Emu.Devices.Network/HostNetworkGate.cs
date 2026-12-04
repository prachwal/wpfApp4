using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Network;

/// <summary>Replaceable parts of the gate, for tests (fake sockets, a fixed clock, a fake resolver).</summary>
public sealed record GateEnvironment
{
    public Func<long>? Clock { get; init; }

    public Func<AddressFamily, SocketType, ProtocolType, Socket>? SocketFactory { get; init; }

    public Func<string, CancellationToken, Task<IPAddress[]>>? Resolver { get; init; }

    public Func<IReadOnlySet<IPAddress>>? LocalAddresses { get; init; }

    public Func<IPAddress, byte[], CancellationToken, Task<byte[]?>>? Pinger { get; init; }
}

/// <summary>A TCP socket the gate opened. Disposing it gives the connection slot back.</summary>
public sealed class HostTcpConnection : IDisposable
{
    private readonly HostNetworkGate _gate;
    private int _disposed;

    internal HostTcpConnection(HostNetworkGate gate, Socket socket)
    {
        _gate = gate;
        Socket = socket;
    }

    public Socket Socket { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            Socket.Dispose();
        }
        finally
        {
            _gate.ReleaseTcp();
        }
    }
}

/// <summary>A connected UDP socket the gate opened (one flow). Disposing it gives the flow slot back.</summary>
public sealed class HostUdpFlow : IDisposable
{
    private readonly HostNetworkGate _gate;
    private int _disposed;

    internal HostUdpFlow(HostNetworkGate gate, Socket socket)
    {
        _gate = gate;
        Socket = socket;
    }

    public Socket Socket { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            Socket.Dispose();
        }
        finally
        {
            _gate.ReleaseUdp();
        }
    }
}

/// <summary>
/// The only place in this assembly that creates a socket, resolves a name or pings (a test enforces it). Every call checks, in this order: the user's consent
/// for this machine copy, the target address (never multicast or reserved; loopback, the host's own addresses and link-local unless
/// <see cref="NetworkOptions.AllowLocalTargets"/>; 10/8, 172.16/12, 192.168/16, 100.64/10 unless <see cref="NetworkOptions.AllowPrivateTargets"/>), the port list,
/// the slot limits, the new-connection rate and the bandwidth. Names are resolved once; only the allowed addresses are handed on and the connection goes to
/// such an address, so a name that turns into a private address (DNS rebinding) never gets through. IPv6 is not supported.
/// </summary>
// perf-reviewed 2026-12-04: not on the emulation hot path (frames reach it only after the guest opens a connection); counters are Interlocked longs, the bandwidth bucket is one lock.
public sealed class HostNetworkGate
{
    private const long DenialLogIntervalMs = 10_000;

    private readonly NetworkOptions _options;
    private readonly NetworkConsent _consent;
    private readonly INetworkAudit _audit;
    private readonly Func<long> _clock;
    private readonly Func<AddressFamily, SocketType, ProtocolType, Socket> _socketFactory;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolver;
    private readonly Func<IReadOnlySet<IPAddress>> _localAddresses;
    private readonly Func<IPAddress, byte[], CancellationToken, Task<byte[]?>> _pinger;
    private readonly HashSet<int> _blockedPorts;
    private readonly Lock _gate = new();
    private readonly long[] _denied = new long[Enum.GetValues<DenyReason>().Length];
    private readonly long[] _deniedSuppressed = new long[Enum.GetValues<DenyReason>().Length];
    private readonly long[] _deniedLastLogged = new long[Enum.GetValues<DenyReason>().Length];

    private IReadOnlySet<IPAddress>? _localCache;
    private long _localCacheTicks;
    private long _connWindowStart;
    private int _connWindowCount;
    private long _icmpWindowStart;
    private int _icmpWindowCount;
    private long _dnsWindowStart;
    private int _dnsWindowCount;
    private double _bandwidthTokens;
    private long _bandwidthTicks;
    private long _openTcp;
    private long _openUdp;
    private long _totalConnections;
    private long _bytesOut;
    private long _bytesIn;
    private long _parserErrors;

    public HostNetworkGate(NetworkOptions options, NetworkConsent consent, INetworkAudit? audit = null, GateEnvironment? environment = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(consent);
        _options = options;
        _consent = consent;
        _audit = audit ?? NullNetworkAudit.Instance;
        _clock = environment?.Clock ?? (static () => Environment.TickCount64);
        _socketFactory = environment?.SocketFactory ?? (static (family, type, protocol) => new Socket(family, type, protocol));
        _resolver = environment?.Resolver ?? (static (name, ct) => Dns.GetHostAddressesAsync(name, ct));
        _localAddresses = environment?.LocalAddresses ?? (static () => HostNetworkPolicy.LocalAddresses());
        _pinger = environment?.Pinger ?? DefaultPingAsync;
        _blockedPorts = [.. options.BlockedPorts];
        _bandwidthTokens = options.MaxBytesPerSecond;
        _bandwidthTicks = _clock();
        if (options.AllowLocalTargets)
        {
            _audit.Notice("Network:AllowLocalTargets is true: guests may reach loopback, link-local and this computer's own addresses.");
        }

        if (options.AllowPrivateTargets)
        {
            _audit.Notice("Network:AllowPrivateTargets is true: guests may reach 10/8, 172.16/12, 192.168/16 and 100.64/10.");
        }
    }

    public NetworkOptions Options => _options;

    public NetworkConsent Consent => _consent;

    public NetworkCounters Counters
    {
        get
        {
            var byReason = new Dictionary<DenyReason, long>();
            long total = 0;
            lock (_gate)
            {
                for (int i = 0; i < _denied.Length; i++)
                {
                    if (_denied[i] != 0)
                    {
                        byReason[(DenyReason)i] = _denied[i];
                        total += _denied[i];
                    }
                }
            }

            return new NetworkCounters(Interlocked.Read(ref _openTcp), Interlocked.Read(ref _openUdp), Interlocked.Read(ref _totalConnections),
                Interlocked.Read(ref _bytesOut), Interlocked.Read(ref _bytesIn), total, byReason, Interlocked.Read(ref _parserErrors));
        }
    }

    /// <summary>Why an address may not be a target, or null when it may. IPv4-mapped IPv6 is judged as IPv4; other IPv6 is not supported.</summary>
    public DenyReason? CheckAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        address = HostNetworkPolicy.Normalize(address);
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return DenyReason.Ipv6;
        }

        Span<byte> b = stackalloc byte[4];
        address.TryWriteBytes(b, out _);
        if (b[0] >= 224)
        {
            return DenyReason.Special; // multicast, reserved 240/4 and the limited broadcast
        }

        if (!_options.AllowLocalTargets && HostNetworkPolicy.IsLocalTarget(address, LocalAddressSet()))
        {
            return DenyReason.Local;
        }

        if (!_options.AllowPrivateTargets && IsPrivate(b))
        {
            return DenyReason.Private;
        }

        return null;
    }

    public bool IsPortBlocked(int port) => _blockedPorts.Contains(port);

    public void NoteParserError() => Interlocked.Increment(ref _parserErrors);

    public void NoteDenied(DenyReason reason, string protocol) => Deny(reason, protocol);

    /// <summary>Takes <paramref name="bytes"/> from the 4 Mb/s budget (both directions share it); false when the budget is empty.</summary>
    public bool TryTakeBandwidth(int bytes)
    {
        lock (_gate)
        {
            long now = _clock();
            double rate = _options.MaxBytesPerSecond / 1000.0;
            _bandwidthTokens = Math.Min(_options.MaxBytesPerSecond, _bandwidthTokens + ((now - _bandwidthTicks) * rate));
            _bandwidthTicks = now;
            if (_bandwidthTokens < bytes)
            {
                return false;
            }

            _bandwidthTokens -= bytes;
            return true;
        }
    }

    /// <summary>Waits until <paramref name="bytes"/> fit in the budget (for streams that can simply be read later).</summary>
    public async Task WaitBandwidthAsync(int bytes, CancellationToken ct)
    {
        while (!TryTakeBandwidth(bytes))
        {
            await Task.Delay(20, ct).ConfigureAwait(false);
        }
    }

    public void AddBytesOut(int bytes) => Interlocked.Add(ref _bytesOut, bytes);

    public void AddBytesIn(int bytes) => Interlocked.Add(ref _bytesIn, bytes);

    /// <summary>Resolves a name once and returns only the IPv4 addresses the policy allows (at most 8); empty when none is allowed or there is no consent.</summary>
    public async Task<IPAddress[]> ResolveAsync(string name, CancellationToken ct)
    {
        if (!_consent.Granted)
        {
            Deny(DenyReason.NoConsent, "dns");
            return [];
        }

        if (!TakeRate(ref _dnsWindowStart, ref _dnsWindowCount, _options.MaxDnsQueriesPerSecond))
        {
            Deny(DenyReason.Dns, "dns");
            return [];
        }

        IPAddress[] all = await _resolver(name, ct).ConfigureAwait(false);
        List<IPAddress> allowed = [];
        DenyReason? firstDenied = null;
        foreach (IPAddress address in all)
        {
            IPAddress normalized = HostNetworkPolicy.Normalize(address);
            if (normalized.AddressFamily != AddressFamily.InterNetwork)
            {
                continue;
            }

            DenyReason? verdict = CheckAddress(normalized);
            if (verdict is null)
            {
                if (!allowed.Contains(normalized) && allowed.Count < 8)
                {
                    allowed.Add(normalized);
                }
            }
            else
            {
                firstDenied ??= verdict;
            }
        }

        if (allowed.Count == 0 && firstDenied is { } reason)
        {
            Deny(reason, "dns");
        }

        return [.. allowed];
    }

    public async Task<HostTcpConnection?> ConnectTcpAsync(IPAddress address, int port, CancellationToken ct)
    {
        if (!CheckOpen(address, port, "tcp", ref _openTcp, _options.MaxTcpConnections, DenyReason.TcpLimit))
        {
            return null;
        }

        Socket? socket = null;
        try
        {
            socket = _socketFactory(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            socket.NoDelay = true;
            _audit.ConnectionOpened("tcp", address.ToString(), port);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_options.ConnectTimeoutMs);
            await socket.ConnectAsync(new IPEndPoint(address, port), timeout.Token).ConfigureAwait(false);
            return new HostTcpConnection(this, socket);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            socket?.Dispose();
            Interlocked.Decrement(ref _openTcp);
            return null;
        }
    }

    public HostUdpFlow? OpenUdp(IPAddress address, int port)
    {
        if (!CheckOpen(address, port, "udp", ref _openUdp, _options.MaxUdpFlows, DenyReason.UdpLimit))
        {
            return null;
        }

        Socket? socket = null;
        try
        {
            socket = _socketFactory(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    socket.IOControl(unchecked((IOControlCode)(-1744830452)), [0, 0, 0, 0], null); // SIO_UDP_CONNRESET off
                }
                catch (SocketException)
                {
                }
                catch (PlatformNotSupportedException)
                {
                }
            }

            socket.Connect(new IPEndPoint(address, port));
            _audit.ConnectionOpened("udp", address.ToString(), port);
            return new HostUdpFlow(this, socket);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            socket?.Dispose();
            Interlocked.Decrement(ref _openUdp);
            return null;
        }
    }

    /// <summary>One ICMP echo to an allowed address (1 per second); the reply payload, or null when refused or unanswered.</summary>
    public async Task<byte[]?> PingAsync(IPAddress address, byte[] data, CancellationToken ct)
    {
        if (!_consent.Granted)
        {
            Deny(DenyReason.NoConsent, "icmp");
            return null;
        }

        if (data.Length > 1400)
        {
            Deny(DenyReason.Malformed, "icmp");
            return null;
        }

        DenyReason? verdict = CheckAddress(address);
        if (verdict is not null)
        {
            Deny(verdict.Value, "icmp");
            return null;
        }

        if (!TakeRate(ref _icmpWindowStart, ref _icmpWindowCount, _options.MaxIcmpPerSecond))
        {
            Deny(DenyReason.Icmp, "icmp");
            return null;
        }

        Interlocked.Increment(ref _totalConnections);
        _audit.ConnectionOpened("icmp", address.ToString(), 0);
        try
        {
            return await _pinger(address, data, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PingException or SocketException or ObjectDisposedException)
        {
            return null;
        }
    }

    internal void ReleaseTcp() => Interlocked.Decrement(ref _openTcp);

    internal void ReleaseUdp() => Interlocked.Decrement(ref _openUdp);

    private static async Task<byte[]?> DefaultPingAsync(IPAddress address, byte[] data, CancellationToken ct)
    {
        using var ping = new Ping();
        PingReply reply = await ping.SendPingAsync(address, TimeSpan.FromSeconds(2), data, new PingOptions(64, false), ct).ConfigureAwait(false);
        return reply.Status == IPStatus.Success ? (reply.Buffer is { Length: > 0 } buffer ? buffer : data) : null;
    }

    private static bool IsPrivate(ReadOnlySpan<byte> b) =>
        b[0] == 10
        || (b[0] == 172 && (b[1] & 0xF0) == 16)
        || (b[0] == 192 && b[1] == 168)
        || (b[0] == 100 && (b[1] & 0xC0) == 64);

    private bool CheckOpen(IPAddress address, int port, string protocol, ref long open, int limit, DenyReason limitReason)
    {
        if (!_consent.Granted)
        {
            Deny(DenyReason.NoConsent, protocol);
            return false;
        }

        DenyReason? verdict = CheckAddress(address);
        if (verdict is not null)
        {
            Deny(verdict.Value, protocol);
            return false;
        }

        if (port is <= 0 or > 65535 || IsPortBlocked(port))
        {
            Deny(DenyReason.Port, protocol);
            return false;
        }

        if (Interlocked.Increment(ref open) > limit)
        {
            Interlocked.Decrement(ref open);
            Deny(limitReason, protocol);
            return false;
        }

        if (!TakeRate(ref _connWindowStart, ref _connWindowCount, _options.MaxNewConnectionsPerSecond))
        {
            Interlocked.Decrement(ref open);
            Deny(DenyReason.Rate, protocol);
            return false;
        }

        Interlocked.Increment(ref _totalConnections);
        return true;
    }

    private bool TakeRate(ref long windowStart, ref int windowCount, int perSecond)
    {
        lock (_gate)
        {
            long now = _clock();
            if (now - windowStart >= 1000)
            {
                windowStart = now;
                windowCount = 0;
            }

            if (windowCount >= perSecond)
            {
                return false;
            }

            windowCount++;
            return true;
        }
    }

    private IReadOnlySet<IPAddress> LocalAddressSet()
    {
        lock (_gate)
        {
            long now = _clock();
            if (_localCache is null || now - _localCacheTicks > 60_000)
            {
                _localCache = _localAddresses();
                _localCacheTicks = now;
            }

            return _localCache;
        }
    }

    private void Deny(DenyReason reason, string protocol)
    {
        long suppressed = 0;
        bool log = false;
        lock (_gate)
        {
            int i = (int)reason;
            _denied[i]++;
            long now = _clock();
            if (_deniedLastLogged[i] == 0 || now - _deniedLastLogged[i] >= DenialLogIntervalMs)
            {
                log = true;
                suppressed = _deniedSuppressed[i];
                _deniedSuppressed[i] = 0;
                _deniedLastLogged[i] = now == 0 ? 1 : now;
            }
            else
            {
                _deniedSuppressed[i]++;
            }
        }

        if (log)
        {
            _audit.Denied(reason, protocol, suppressed);
        }
    }
}
