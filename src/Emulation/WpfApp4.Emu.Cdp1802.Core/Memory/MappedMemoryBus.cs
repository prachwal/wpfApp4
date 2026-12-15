using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Embersail.Core.Memory;

/// <summary>Frozen 16-bit memory map produced by <see cref="MemoryMapBuilder"/>.</summary>
public sealed class MappedMemoryBus : IMemoryBus
{
    private readonly ReadOnlyMemory<MemoryRegion> regions;
    private readonly MemoryRegion?[] lookup;
    private readonly byte unmappedFill;

    internal MappedMemoryBus(
        MemoryRegion[] regions,
        MemoryRegion?[] lookup,
        UnmappedAccessPolicy unmappedPolicy,
        byte unmappedFill)
    {
        this.regions = regions;
        this.lookup = lookup;
        UnmappedPolicy = unmappedPolicy;
        this.unmappedFill = unmappedFill;
        Signature = ComputeSignature(regions, unmappedPolicy, unmappedFill);
    }

    /// <summary>Gets the mapped regions in registration order.</summary>
    public ReadOnlyMemory<MemoryRegion> Regions => regions;

    /// <summary>Gets the policy applied to unmapped addresses.</summary>
    public UnmappedAccessPolicy UnmappedPolicy { get; }

    /// <summary>Gets the stable signature of the mapped regions.</summary>
    public string Signature { get; }

    /// <inheritdoc />
    public byte Read(ushort address)
    {
        var region = lookup[address];
        if (region is null)
        {
            if (UnmappedPolicy == UnmappedAccessPolicy.Throw)
            {
                throw new InvalidOperationException($"Memory address 0x{address:X4} is not mapped.");
            }

            return unmappedFill;
        }

        return region.Device.Read(region.DeviceOffset + (address - region.Start));
    }

    /// <summary>Inspects a byte without triggering device side effects.</summary>
    /// <param name="address">The memory address to inspect.</param>
    /// <param name="value">The inspected byte when the read succeeded.</param>
    /// <returns><see langword="true"/> when the value could be inspected.</returns>
    public bool TryPeek(ushort address, out byte value)
    {
        var region = lookup[address];
        if (region is null)
        {
            value = 0;
            return false;
        }

        if (region.Device is IMemoryInspectable inspectable)
        {
            return inspectable.TryPeek(region.DeviceOffset + (address - region.Start), out value);
        }

        value = 0;
        return false;
    }

    /// <inheritdoc />
    public void Write(ushort address, byte value)
    {
        var region = lookup[address];
        if (region is null)
        {
            if (UnmappedPolicy == UnmappedAccessPolicy.Throw)
            {
                throw new InvalidOperationException($"Memory write to unmapped address 0x{address:X4}.");
            }

            return;
        }

        region.Device.Write(region.DeviceOffset + (address - region.Start), value);
    }

    private static string ComputeSignature(
        IReadOnlyList<MemoryRegion> regions,
        UnmappedAccessPolicy policy,
        byte fill)
    {
        var builder = new StringBuilder()
            .Append("policy=")
            .Append(policy)
            .Append(";fill=")
            .Append(fill.ToString("X2", CultureInfo.InvariantCulture));
        foreach (var region in regions.OrderBy(region => region.Start))
        {
            builder.Append('|')
                .Append(region.Id)
                .Append('@')
                .Append(region.Start.ToString("X4", CultureInfo.InvariantCulture))
                .Append(':')
                .Append(region.Length.ToString("X4", CultureInfo.InvariantCulture))
                .Append(':')
                .Append(region.DeviceOffset.ToString(CultureInfo.InvariantCulture))
                .Append(':')
                .Append(region.Device.GetType().FullName)
                .Append(':')
                .Append(region.Device is Snapshots.IStatefulDevice stateful
                    ? $"{stateful.DeviceId}/{stateful.Configuration}"
                    : region.Device.Size.ToString(CultureInfo.InvariantCulture));
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
