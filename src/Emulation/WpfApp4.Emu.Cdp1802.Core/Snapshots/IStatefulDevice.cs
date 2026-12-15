namespace Embersail.Core.Snapshots;

/// <summary>Contract for devices that participate in a full machine snapshot.</summary>
public interface IStatefulDevice
{
    /// <summary>Gets the stable device identifier used to validate restores.</summary>
    string DeviceId { get; }

    /// <summary>Gets the configuration signature, for example the device geometry.</summary>
    string Configuration { get; }

    /// <summary>Captures the device state without performing bus transfers.</summary>
    /// <returns>The captured state.</returns>
    DeviceState CaptureDeviceState();

    /// <summary>Validates a captured state without mutating the device.</summary>
    /// <param name="state">The state to validate.</param>
    /// <exception cref="ArgumentException">The state does not belong to this device.</exception>
    void ValidateRestore(DeviceState state);

    /// <summary>Restores the device state without replaying bus transfers.</summary>
    /// <param name="state">The previously captured state.</param>
    void RestoreDeviceState(DeviceState state);
}
