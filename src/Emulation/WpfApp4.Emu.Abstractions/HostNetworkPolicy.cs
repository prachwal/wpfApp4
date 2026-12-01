using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace WpfApp4.Emu.Abstractions;

/// <summary>Adresy hosta i łącza lokalnego niedostępne dla emulowanych urządzeń domyślnie.</summary>
public static class HostNetworkPolicy
{
    public static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    public static bool IsLocalTarget(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        address = Normalize(address);
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal) return true;
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] bytes = address.GetAddressBytes();
        return bytes[0] == 0 || (bytes[0] == 169 && bytes[1] == 254);
    }

    public static HashSet<IPAddress> LocalAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .SelectMany(static nic => nic.GetIPProperties().UnicastAddresses)
        .Select(static address => Normalize(address.Address)).ToHashSet();

    public static bool IsLocalTarget(IPAddress address, IReadOnlySet<IPAddress> localAddresses) =>
        IsLocalTarget(address) || localAddresses.Contains(Normalize(address));
}
