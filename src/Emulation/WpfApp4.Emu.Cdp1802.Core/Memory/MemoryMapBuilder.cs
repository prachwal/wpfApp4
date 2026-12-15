namespace Embersail.Core.Memory;

/// <summary>Builder that validates, freezes and produces a <see cref="MappedMemoryBus"/>.</summary>
public sealed class MemoryMapBuilder
{
    private readonly List<MemoryRegion> regions = [];
    private UnmappedAccessPolicy unmappedPolicy = UnmappedAccessPolicy.ReturnConstant;
    private byte unmappedFill = 0xFF;
    private bool built;

    /// <summary>Adds a device region to the map.</summary>
    /// <param name="id">The unique region identifier.</param>
    /// <param name="start">The first processor address of the region.</param>
    /// <param name="length">The number of mapped bytes.</param>
    /// <param name="device">The mapped device.</param>
    /// <param name="deviceOffset">The first device offset exposed at <paramref name="start"/>.</param>
    /// <returns>This builder, for chaining.</returns>
    public MemoryMapBuilder Map(string id, ushort start, int length, IMemoryDevice device, int deviceOffset = 0)
    {
        EnsureNotBuilt();
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(device);
        if (regions.Exists(region => string.Equals(region.Id, id, StringComparison.Ordinal)))
        {
            throw new ArgumentException($"Region '{id}' is already mapped.", nameof(id));
        }

        if (length <= 0 || length > 65536)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "Region length must be between 1 and 65536 bytes.");
        }

        if ((long)start + length > 65536)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "Region exceeds the 16-bit address space.");
        }

        if (deviceOffset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(deviceOffset), "Device offset must not be negative.");
        }

        if ((long)deviceOffset + length > device.Size)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "Region exceeds the device size.");
        }

        var end = start + length;
        if (regions.Exists(region => start < region.End && region.Start < end))
        {
            throw new ArgumentException($"Region '{id}' overlaps an existing region.", nameof(id));
        }

        regions.Add(new MemoryRegion(id, start, length, device, deviceOffset));
        return this;
    }

    /// <summary>Configures the behaviour of addresses that are not mapped.</summary>
    /// <param name="policy">The policy applied to unmapped addresses.</param>
    /// <param name="fill">The byte returned by reads when the policy returns a constant.</param>
    /// <returns>This builder, for chaining.</returns>
    public MemoryMapBuilder WithUnmappedAccess(UnmappedAccessPolicy policy, byte fill = 0xFF)
    {
        EnsureNotBuilt();
        if (!Enum.IsDefined(policy))
        {
            throw new ArgumentOutOfRangeException(nameof(policy), "Unknown unmapped access policy.");
        }

        unmappedPolicy = policy;
        unmappedFill = fill;
        return this;
    }

    /// <summary>Validates the configuration and produces the frozen bus.</summary>
    /// <returns>The mapped memory bus.</returns>
    public MappedMemoryBus Build()
    {
        EnsureNotBuilt();
        var lookup = new MemoryRegion?[65536];
        foreach (var region in regions)
        {
            for (var address = region.Start; address < region.End; address++)
            {
                lookup[address] = region;
            }
        }

        built = true;
        return new MappedMemoryBus([.. regions], lookup, unmappedPolicy, unmappedFill);
    }

    private void EnsureNotBuilt()
    {
        if (built)
        {
            throw new InvalidOperationException("The memory map builder has already produced a bus.");
        }
    }
}
