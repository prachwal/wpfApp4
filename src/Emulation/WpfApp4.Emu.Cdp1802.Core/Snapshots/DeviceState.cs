namespace Embersail.Core.Snapshots;

/// <summary>Opaque, device-owned state captured at a machine snapshot boundary.</summary>
public sealed class DeviceState
{
    /// <summary>Initializes a new instance of the <see cref="DeviceState"/> class.</summary>
    /// <param name="deviceId">The stable device identifier.</param>
    /// <param name="configuration">The device configuration signature, for example its geometry.</param>
    /// <param name="payload">The device-defined payload, copied by the constructor.</param>
    public DeviceState(string deviceId, string configuration, ReadOnlySpan<byte> payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration);
        DeviceId = deviceId;
        Configuration = configuration;
        Payload = payload.ToArray();
    }

    /// <summary>Gets the stable device identifier.</summary>
    public string DeviceId { get; }

    /// <summary>Gets the device configuration signature.</summary>
    public string Configuration { get; }

    /// <summary>Gets the device-defined payload.</summary>
    public ReadOnlyMemory<byte> Payload { get; }
}
