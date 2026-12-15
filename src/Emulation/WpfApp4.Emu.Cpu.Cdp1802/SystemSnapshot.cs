using Embersail.Core.Memory;
using Embersail.Core.Snapshots;

namespace Embersail.Cdp1802;

/// <summary>Snapshot of the processor together with host devices at one cycle boundary.</summary>
/// <remarks>
/// The host owns memory and device lifecycles; this type only composes their captured
/// state with the processor snapshot. Restore validates every part before it mutates
/// anything and never performs bus transfers.
/// </remarks>
public sealed class SystemSnapshot
{
    private readonly DeviceState[] devices;
    private readonly FirmwareIdentity[] firmware;

    private SystemSnapshot(
        CpuSnapshot cpu,
        string memoryMapSignature,
        DeviceState[] devices,
        FirmwareIdentity[] firmware)
    {
        Cpu = cpu;
        MemoryMapSignature = memoryMapSignature;
        this.devices = devices;
        this.firmware = firmware;
    }

    /// <summary>Gets the processor snapshot.</summary>
    public CpuSnapshot Cpu { get; }

    /// <summary>Gets the signature of the memory map the snapshot belongs to.</summary>
    public string MemoryMapSignature { get; }

    /// <summary>Gets the captured device states ordered by device identifier.</summary>
    public ReadOnlyMemory<DeviceState> Devices => devices;

    /// <summary>Gets the ROM identities ordered by fingerprint.</summary>
    public ReadOnlyMemory<FirmwareIdentity> Firmware => firmware;

    /// <summary>Captures the CPU, the devices and the firmware identity.</summary>
    /// <param name="cpu">The processor to capture.</param>
    /// <param name="memory">The mapped memory the system uses.</param>
    /// <param name="devices">The stateful devices of the host.</param>
    /// <param name="firmware">The ROM devices whose fingerprints identify the firmware.</param>
    /// <returns>The immutable system snapshot.</returns>
    public static SystemSnapshot Capture(
        Cpu cpu,
        MappedMemoryBus memory,
        IEnumerable<IStatefulDevice> devices,
        IEnumerable<RomDevice> firmware)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(firmware);
        var states = devices
            .Select(device => device.CaptureDeviceState())
            .OrderBy(state => state.DeviceId, StringComparer.Ordinal)
            .ToArray();
        if (states.Select(state => state.DeviceId).Distinct(StringComparer.Ordinal).Count() != states.Length)
        {
            throw new ArgumentException("Device identifiers must be unique.", nameof(devices));
        }

        var firmwareIdentities = firmware
            .Select(device => new FirmwareIdentity(device.Size, device.Fingerprint))
            .OrderBy(identity => identity.Fingerprint, StringComparer.Ordinal)
            .ToArray();
        return new SystemSnapshot(cpu.Snapshot(), memory.Signature, states, firmwareIdentities);
    }

    /// <summary>Restores the CPU and the devices after validating the whole configuration.</summary>
    /// <param name="cpu">The processor to restore.</param>
    /// <param name="memory">The mapped memory the system uses.</param>
    /// <param name="devices">The stateful devices of the host.</param>
    /// <param name="firmware">The ROM devices of the host.</param>
    public void Restore(
        Cpu cpu,
        MappedMemoryBus memory,
        IReadOnlyList<IStatefulDevice> devices,
        IReadOnlyList<RomDevice> firmware)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(firmware);
        if (!string.Equals(memory.Signature, MemoryMapSignature, StringComparison.Ordinal))
        {
            throw new ArgumentException("Memory map signature does not match the snapshot.", nameof(memory));
        }

        var currentFirmware = firmware
            .Select(device => new FirmwareIdentity(device.Size, device.Fingerprint))
            .OrderBy(identity => identity.Fingerprint, StringComparer.Ordinal)
            .ToArray();
        if (!currentFirmware.SequenceEqual(this.firmware))
        {
            throw new ArgumentException("Firmware does not match the snapshot.", nameof(firmware));
        }

        var byId = new Dictionary<string, IStatefulDevice>(StringComparer.Ordinal);
        foreach (var device in devices)
        {
            ArgumentNullException.ThrowIfNull(device);
            if (!byId.TryAdd(device.DeviceId, device))
            {
                throw new ArgumentException($"Duplicate device '{device.DeviceId}'.", nameof(devices));
            }
        }

        if (byId.Count != this.devices.Length)
        {
            throw new ArgumentException("Device set does not match the snapshot.", nameof(devices));
        }

        var toRestore = new List<(IStatefulDevice Device, DeviceState State)>();
        foreach (var state in this.devices)
        {
            if (!byId.TryGetValue(state.DeviceId, out var device))
            {
                throw new ArgumentException($"Device '{state.DeviceId}' is missing.", nameof(devices));
            }

            if (!string.Equals(device.Configuration, state.Configuration, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Device '{state.DeviceId}' configuration does not match the snapshot.",
                    nameof(devices));
            }

            device.ValidateRestore(state);
            toRestore.Add((device, state));
        }

        cpu.Restore(Cpu);
        foreach (var (device, state) in toRestore)
        {
            device.RestoreDeviceState(state);
        }
    }
}
