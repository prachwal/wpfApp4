using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Runtime.Memory;

public sealed class PortMapBuilder
{
    private readonly List<PortRegion> _regions = [];

    public PortMapBuilder Device(ushort first, ushort count, IPortMapped device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (count == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Liczba portów musi być dodatnia.");
        }

        if ((uint)first + count > ushort.MaxValue + 1u)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Zakres przekracza 16-bitową przestrzeń portów.");
        }

        _regions.Add(new PortRegion(first, count, device));
        return this;
    }

    public CompiledPortMap Build()
    {
        var regions = _regions.ToArray();
        Array.Sort(regions, static (left, right) => left.First.CompareTo(right.First));

        for (var index = 1; index < regions.Length; index++)
        {
            var previous = regions[index - 1];
            var current = regions[index];
            if ((uint)previous.First + previous.Count > current.First)
            {
                throw new MemoryMapException($"Porty urządzenia {previous.Device.Name} nachodzą na urządzenie {current.Device.Name}.");
            }
        }

        return new CompiledPortMap(regions);
    }
}

internal sealed record PortRegion(ushort First, ushort Count, IPortMapped Device);
