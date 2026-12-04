namespace WpfApp4.Emu.Devices.Network;

/// <summary>Creates the backend named in a configuration. Only <c>net-none</c> so far; hub and SLIRP come with T16 stage 5, after the security review.</summary>
public static class NetworkBackendFactory
{
    public const string NetNone = "net-none";

    public static bool IsKnown(string? kind) => string.IsNullOrWhiteSpace(kind) || string.Equals(kind.Trim(), NetNone, StringComparison.OrdinalIgnoreCase);

    public static INetworkBackend Create(string? kind) => IsKnown(kind)
        ? NullNetworkBackend.Instance
        : throw new ArgumentOutOfRangeException(nameof(kind), kind, $"Network backend '{kind}' is not available (only '{NetNone}').");
}
