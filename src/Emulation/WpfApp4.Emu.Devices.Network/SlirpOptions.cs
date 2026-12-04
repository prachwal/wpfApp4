namespace WpfApp4.Emu.Devices.Network;

/// <summary>The small network the guest sees behind the SLIRP backend (10.0.2.0/24). Policy and limits are in <see cref="NetworkOptions"/> and <see cref="HostNetworkGate"/>.</summary>
public sealed record SlirpOptions(
    byte[]? GuestMac = null,
    uint GuestIp = 0x0A00020F,       // 10.0.2.15
    uint GatewayIp = 0x0A000202,     // 10.0.2.2
    uint Netmask = 0xFFFFFF00,       // 255.255.255.0
    uint DnsIp = 0x0A000203);        // 10.0.2.3
