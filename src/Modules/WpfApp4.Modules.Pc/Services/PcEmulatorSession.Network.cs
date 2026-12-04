using Microsoft.Extensions.Logging;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Services;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// The NE2000 of the Generic PC 386 (T16 stages 4 and 5). A <c>net-hub</c> or <c>net-slirp</c> attachment is a cable to nowhere until the user ticks "Allow network
/// connections" in the panel (<see cref="NetworkConsent"/>): per copy, off for every new build (start, reset, profile change), never kept, never set from MCP.
/// The sockets of the SLIRP exist only behind <see cref="HostNetworkGate"/>; the exceptions for loopback and private networks come from the settings file only.
/// </summary>
public sealed partial class PcEmulatorSession
{
    /// <summary>The configuration (or the running machine) has an NE2000.</summary>
    public bool HasNetwork
    {
        get
        {
            lock (_sync)
            {
                return _build is not null ? _build.Network is not null : Is386 && PcHardwareMapper.Network(_configuration) is not null;
            }
        }
    }

    /// <summary>The card as the MCP and the screen see it; null while there is none. Counters are live while the machine runs.</summary>
    public EmulatorNetwork? DescribeNetwork()
    {
        lock (_sync)
        {
            Ne2000? card = _build?.Network;
            Ne2000Config? config = card is null ? (Is386 ? PcHardwareMapper.Network(_configuration) : null) : null;
            if (card is null && config is null)
            {
                return null;
            }

            string requested = PcHardwareMapper.RequestedNetworkBackend(_activeConfiguration ?? _configuration) ?? AttachmentIds.NetNone;
            if (card is null)
            {
                return new EmulatorNetwork("ne2000", NetworkBackendFactory.NetNone, requested, false, config!.BasePort, config.Irq,
                    config.MacAddress ?? string.Empty, 0, 0, 0, 0, 0);
            }

            Ne2000Stats stats = card.Stats;
            var gated = card.Backend as ConsentGatedBackend;
            NetworkOptions policy = NetworkHost.Default.Options;
            EmulatorNetworkHost? host = gated?.Counters is { } c
                ? new EmulatorNetworkHost(c.OpenTcp, c.OpenUdp, c.TotalConnections, c.BytesOut, c.BytesIn, c.DeniedTotal,
                    c.DeniedByReason.ToDictionary(item => DenyReasonName(item.Key), item => item.Value), c.ParserErrors)
                : null;
            return new EmulatorNetwork("ne2000", card.Backend.Name, requested, card.Backend.Connected, card.BasePort, card.Irq, FormatMac(card.MacAddress),
                stats.TxPackets, stats.RxPackets, stats.TxBytes, stats.RxBytes, stats.DroppedRxPackets,
                gated?.Consent.Granted ?? false, policy.AllowLocalTargets, policy.AllowPrivateTargets, host);
        }
    }

    private static int _hubMacCounter = -1;
    private readonly int _hubMacIndex = Interlocked.Increment(ref _hubMacCounter);

    /// <summary>
    /// Two copies on one hub must not share a MAC address: without a <c>mac</c> setting on the <c>lan</c> attachment, copy N gets 52:54:00:12:34:(56 + N),
    /// the first copy keeps the default. A MAC the user set is left alone (the hub warns once about a clash).
    /// </summary>
    private Ne2000Config? UniqueHubMac(Ne2000Config? config) =>
        config is { BackendKind: NetworkBackendFactory.NetHub, MacAddress: null }
            ? config with { MacAddress = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"52:54:00:12:34:{(0x56 + _hubMacIndex) & 0xFF:x2}") }
            : config;

    private ConsentGatedBackend? GatedBackendUnsafe => _build?.Network?.Backend as ConsentGatedBackend;

    /// <summary>The user's consent for this copy to use its hub or SLIRP. False for every new build; ignored while the card has no hub or SLIRP or the machine is off.</summary>
    public bool NetworkConsent
    {
        get
        {
            lock (_sync)
            {
                return GatedBackendUnsafe?.Consent.Granted ?? false;
            }
        }
        set
        {
            lock (_sync)
            {
                GatedBackendUnsafe?.Consent.Set(value);
            }
        }
    }

    /// <summary>The card has a hub or SLIRP the user could allow (the machine is built and the attachment is not <c>net-none</c>).</summary>
    public bool CanAllowNetwork
    {
        get
        {
            lock (_sync)
            {
                return GatedBackendUnsafe is not null;
            }
        }
    }

    private static string FormatMac(ReadOnlySpan<byte> mac) => Convert.ToHexString(mac).Insert(10, ":").Insert(8, ":").Insert(6, ":").Insert(4, ":").Insert(2, ":").ToLowerInvariant();

    private static string DenyReasonName(DenyReason reason) => char.ToLowerInvariant(reason.ToString()[0]) + reason.ToString()[1..];

    private void LogNetworkBuiltUnsafe()
    {
        if (_build?.Network is not { } card)
        {
            return;
        }

        string requested = PcHardwareMapper.RequestedNetworkBackend(_activeConfiguration ?? _configuration) ?? AttachmentIds.NetNone;
        LogNetworkCard(card.BasePort, card.Irq, card.Backend.Name);
        if (requested != AttachmentIds.NetNone)
        {
            LogNetworkRequestedNotConnected(requested);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Network: NE2000 at {Port:X}h, IRQ {Irq}, backend {Backend}")]
    private partial void LogNetworkCard(int port, int irq, string backend);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Network: the configuration asks for {Requested}; it stays a cable to nowhere until the user allows network connections in the panel")]
    private partial void LogNetworkRequestedNotConnected(string requested);
}
