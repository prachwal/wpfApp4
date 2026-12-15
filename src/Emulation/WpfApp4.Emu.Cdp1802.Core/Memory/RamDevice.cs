using Embersail.Core.Snapshots;

namespace Embersail.Core.Memory;

/// <summary>Mutable RAM device with a defensive copy of its initial contents.</summary>
public sealed class RamDevice : IMemoryDevice, IMemoryInspectable, IStatefulDevice
{
    private readonly byte[] contents;

    /// <summary>Initializes a new instance of the <see cref="RamDevice"/> class filled with zeros.</summary>
    /// <param name="size">The number of bytes, from 1 to 65536.</param>
    /// <param name="deviceId">The stable device identifier used in snapshots.</param>
    public RamDevice(int size, string deviceId = "ram")
    {
        if (size is < 1 or > 65536)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "RAM size must be between 1 and 65536 bytes.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        contents = new byte[size];
        DeviceId = deviceId;
    }

    /// <summary>Initializes a new instance of the <see cref="RamDevice"/> class from initial contents.</summary>
    /// <param name="initialContents">The bytes copied into the device.</param>
    /// <param name="deviceId">The stable device identifier used in snapshots.</param>
    public RamDevice(ReadOnlySpan<byte> initialContents, string deviceId = "ram")
    {
        if (initialContents.IsEmpty || initialContents.Length > 65536)
        {
            throw new ArgumentException("RAM contents must contain between 1 and 65536 bytes.", nameof(initialContents));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        contents = initialContents.ToArray();
        DeviceId = deviceId;
    }

    /// <summary>Gets the stable device identifier.</summary>
    public string DeviceId { get; }

    /// <summary>Gets the device configuration signature.</summary>
    public string Configuration => contents.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public int Size => contents.Length;

    /// <inheritdoc />
    public byte Read(int offset)
    {
        ValidateOffset(offset);
        return contents[offset];
    }

    /// <inheritdoc />
    public void Write(int offset, byte value)
    {
        ValidateOffset(offset);
        contents[offset] = value;
    }

    /// <inheritdoc />
    public bool TryPeek(int offset, out byte value)
    {
        if (offset < 0 || offset >= contents.Length)
        {
            value = 0;
            return false;
        }

        value = contents[offset];
        return true;
    }

    /// <summary>Captures the RAM contents without performing bus transfers.</summary>
    /// <returns>The captured state.</returns>
    public DeviceState CaptureDeviceState() => new(DeviceId, Configuration, contents);

    /// <summary>Validates a captured state without mutating the device.</summary>
    /// <param name="state">The state to validate.</param>
    public void ValidateRestore(DeviceState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!string.Equals(state.DeviceId, DeviceId, StringComparison.Ordinal)
            || !string.Equals(state.Configuration, Configuration, StringComparison.Ordinal))
        {
            throw new ArgumentException("Device state does not match this RAM device.", nameof(state));
        }

        if (state.Payload.Length != contents.Length)
        {
            throw new ArgumentException("Device state size does not match the RAM device.", nameof(state));
        }
    }

    /// <summary>Restores the RAM contents without performing bus transfers.</summary>
    /// <param name="state">The previously captured state.</param>
    public void RestoreDeviceState(DeviceState state)
    {
        ValidateRestore(state);
        state.Payload.Span.CopyTo(contents);
    }

    private void ValidateOffset(int offset)
    {
        if (offset < 0 || offset >= contents.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "Offset is outside the device.");
        }
    }
}
