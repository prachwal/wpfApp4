using Microsoft.Extensions.Logging;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Services;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// The NE2000 of the Generic PC 386 (T16 stage 4). Its backend is <c>net-none</c>: a hub or SLIRP attachment in the configuration is stored and reported
/// (<see cref="EmulatorNetwork.RequestedBackend"/>) but not connected. A connection to the host needs the user's consent in the panel and is never set from MCP.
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
            return new EmulatorNetwork("ne2000", card.Backend.Name, requested, card.Backend.Connected, card.BasePort, card.Irq, FormatMac(card.MacAddress),
                stats.TxPackets, stats.RxPackets, stats.TxBytes, stats.RxBytes, stats.DroppedRxPackets);
        }
    }

    private static string FormatMac(ReadOnlySpan<byte> mac) => Convert.ToHexString(mac).Insert(10, ":").Insert(8, ":").Insert(6, ":").Insert(4, ":").Insert(2, ":").ToLowerInvariant();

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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Network: the configuration asks for {Requested}; it is stored but not connected (the card stays on net-none)")]
    private partial void LogNetworkRequestedNotConnected(string requested);
}
