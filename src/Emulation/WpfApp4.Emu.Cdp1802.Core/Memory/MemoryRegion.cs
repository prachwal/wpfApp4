namespace Embersail.Core.Memory;

/// <summary>Immutable description of one device mapped into the address space.</summary>
public sealed class MemoryRegion
{
    /// <summary>Initializes a new instance of the <see cref="MemoryRegion"/> class.</summary>
    /// <param name="id">The unique region identifier.</param>
    /// <param name="start">The first processor address of the region.</param>
    /// <param name="length">The number of mapped bytes.</param>
    /// <param name="device">The mapped device.</param>
    /// <param name="deviceOffset">The first device offset exposed at <paramref name="start"/>.</param>
    public MemoryRegion(string id, int start, int length, IMemoryDevice device, int deviceOffset)
    {
        Id = id;
        Start = start;
        Length = length;
        Device = device;
        DeviceOffset = deviceOffset;
    }

    /// <summary>Gets the unique region identifier.</summary>
    public string Id { get; }

    /// <summary>Gets the first processor address of the region.</summary>
    public int Start { get; }

    /// <summary>Gets the number of mapped bytes.</summary>
    public int Length { get; }

    /// <summary>Gets the exclusive end address of the region.</summary>
    public int End => Start + Length;

    /// <summary>Gets the mapped device.</summary>
    public IMemoryDevice Device { get; }

    /// <summary>Gets the first device offset exposed at <see cref="Start"/>.</summary>
    public int DeviceOffset { get; }
}
