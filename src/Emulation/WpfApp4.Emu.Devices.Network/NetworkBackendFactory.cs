using System.Collections.Concurrent;

namespace WpfApp4.Emu.Devices.Network;

/// <summary>What the backends of this process share: the policy options (from the settings file or the environment), the audit sink and the named hubs.</summary>
public sealed class NetworkHost
{
    private readonly ConcurrentDictionary<string, VirtualEthernetHub> _hubs = new(StringComparer.OrdinalIgnoreCase);

    public NetworkHost(NetworkOptions? options = null, INetworkAudit? audit = null, GateEnvironment? environment = null)
    {
        Options = options ?? new NetworkOptions();
        Audit = audit ?? NullNetworkAudit.Instance;
        Environment = environment;
    }

    /// <summary>The host the machines use unless a test hands in its own. The app sets it once at start-up (<c>PcModule</c>).</summary>
    public static NetworkHost Default { get; set; } = new();

    public NetworkOptions Options { get; }

    public INetworkAudit Audit { get; }

    public GateEnvironment? Environment { get; }

    public VirtualEthernetHub GetHub(string name = "default") => _hubs.GetOrAdd(name, n => new VirtualEthernetHub(n, Audit, Environment?.Clock));
}

/// <summary>Creates the backend named in a configuration: <c>net-none</c> (a cable to nowhere), <c>net-hub</c> and <c>net-slirp</c> (both behind the user's consent).</summary>
public static class NetworkBackendFactory
{
    public const string NetNone = "net-none";
    public const string NetHub = "net-hub";
    public const string NetSlirp = "net-slirp";

    public static bool IsKnown(string? kind) => string.IsNullOrWhiteSpace(kind) || IsNone(kind) || IsHub(kind) || IsSlirp(kind);

    /// <summary>The canonical id for a known kind (empty means <c>net-none</c>), or null when unknown.</summary>
    public static string? Normalize(string? kind) => string.IsNullOrWhiteSpace(kind) || IsNone(kind) ? NetNone : IsHub(kind) ? NetHub : IsSlirp(kind) ? NetSlirp : null;

    public static INetworkBackend Create(string? kind, NetworkHost? host = null, string? hubName = null) => Normalize(kind) switch
    {
        NetNone => NullNetworkBackend.Instance,
        NetHub or NetSlirp => new ConsentGatedBackend(Normalize(kind)!, host ?? NetworkHost.Default, hubName),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, $"Network backend '{kind}' is not available (only '{NetNone}', '{NetHub}', '{NetSlirp}')."),
    };

    private static bool IsNone(string kind) => string.Equals(kind.Trim(), NetNone, StringComparison.OrdinalIgnoreCase);

    private static bool IsHub(string kind) => string.Equals(kind.Trim(), NetHub, StringComparison.OrdinalIgnoreCase);

    private static bool IsSlirp(string kind) => string.Equals(kind.Trim(), NetSlirp, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A hub or SLIRP attachment before and after the user's consent. Until <see cref="Consent"/> is granted it is a cable to nowhere (like <c>net-none</c>): no hub
/// port, no SLIRP, no socket exists. Granting creates the real backend; withdrawing closes it (every socket goes with it). The consent is born off, belongs to
/// this one machine copy, is never stored and only the panel sets it. The card calls it on the emulation thread, the consent changes on the UI thread.
/// </summary>
// perf-reviewed 2026-12-04: only exists when the configuration attaches net-hub or net-slirp; per frame it adds one volatile read and one interface call, no allocation;
// without a card or with net-none nothing of it exists (AtBusPerformanceTests unchanged within noise, see docs/import/t16-pc386.md stage 5).
public sealed class ConsentGatedBackend : INetworkBackend
{
    private readonly NetworkHost _host;
    private readonly Lock _gate = new();
    private INetworkBackend? _inner;
    private int _disposed;

    private readonly string _hubName;

    public ConsentGatedBackend(string kind, NetworkHost host, string? hubName = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        RequestedKind = kind;
        _hubName = string.IsNullOrWhiteSpace(hubName) ? "default" : hubName.Trim();
        _host = host;
        Consent = new NetworkConsent();
        Consent.Changed += Apply;
    }

    public NetworkConsent Consent { get; }

    /// <summary><c>net-hub</c> or <c>net-slirp</c>.</summary>
    public string RequestedKind { get; }

    /// <summary>What is connected now: the requested kind while consent is on, <c>net-none</c> otherwise.</summary>
    public string Name => Volatile.Read(ref _inner) is null ? NetworkBackendFactory.NetNone : RequestedKind;

    public bool Connected => Volatile.Read(ref _inner)?.Connected ?? false;

    /// <summary>Connections, bytes and refusals of the SLIRP while it runs; null for the hub or without consent.</summary>
    public NetworkCounters? Counters => (Volatile.Read(ref _inner) as SlirpNetworkBackend)?.Counters;

    public void SendFrame(ReadOnlySpan<byte> frame) => Volatile.Read(ref _inner)?.SendFrame(frame);

    public bool TryReceiveFrame(Span<byte> buffer, out int length)
    {
        INetworkBackend? inner = Volatile.Read(ref _inner);
        if (inner is null)
        {
            length = 0;
            return false;
        }

        return inner.TryReceiveFrame(buffer, out length);
    }

    public void Reset() => Volatile.Read(ref _inner)?.Reset();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Consent.Changed -= Apply;
        Consent.Set(false);
        Apply(false);
    }

    private void Apply(bool granted)
    {
        INetworkBackend? old;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 && granted)
            {
                return;
            }

            old = _inner;
            if (granted && old is null)
            {
                _inner = RequestedKind == NetworkBackendFactory.NetHub
                    ? _host.GetHub(_hubName).Connect()
                    : new SlirpNetworkBackend(new HostNetworkGate(_host.Options, Consent, _host.Audit, _host.Environment));
                _host.Audit.ConsentChanged(RequestedKind, true);
                return;
            }

            if (granted)
            {
                return;
            }

            _inner = null;
        }

        if (old is not null)
        {
            old.Dispose();
            _host.Audit.ConsentChanged(RequestedKind, false);
        }
    }
}
