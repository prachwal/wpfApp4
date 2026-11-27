using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Runtime.Memory;

public sealed class MemoryMapBuilder
{
    private readonly List<MemoryRegion> _regions = [];

    public MemoryMapBuilder Ram(uint start, uint length)
    {
        ValidateRange(start, length);
        _regions.Add(MemoryRegion.Ram(start, length));
        return this;
    }

    public MemoryMapBuilder Rom(uint start, ReadOnlyMemory<byte> image)
    {
        if (image.IsEmpty)
        {
            throw new ArgumentException("Obraz ROM nie może być pusty.", nameof(image));
        }

        var length = (uint)image.Length;
        ValidateRange(start, length);
        _regions.Add(MemoryRegion.Rom(start, image.ToArray()));
        return this;
    }

    public MemoryMapBuilder Device(uint start, uint length, IMemoryMapped device)
    {
        ArgumentNullException.ThrowIfNull(device);
        ValidateRange(start, length);
        _regions.Add(MemoryRegion.MappedDevice(start, length, device));
        return this;
    }

    public CompiledMemoryMap Build()
    {
        var regions = _regions.ToArray();
        Array.Sort(regions, static (left, right) => left.Start.CompareTo(right.Start));

        for (var index = 1; index < regions.Length; index++)
        {
            var previous = regions[index - 1];
            var current = regions[index];
            if ((ulong)previous.Start + previous.Length > current.Start)
            {
                throw new MemoryMapException($"{previous.Name} overlaps {current.Name}.");
            }
        }

        return new CompiledMemoryMap(regions);
    }

    private static void ValidateRange(uint start, uint length)
    {
        if (length == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "Długość regionu musi być dodatnia.");
        }

        if ((ulong)start + length > CompiledMemoryMap.AddressSpaceSize)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "Region przekracza 24-bitową przestrzeń adresową.");
        }
    }
}

internal sealed class MemoryRegion
{
    private MemoryRegion(uint start, uint length, string name, byte[]? bytes, bool isRom, IMemoryMapped? device)
    {
        Start = start;
        Length = length;
        Name = name;
        Bytes = bytes;
        IsRom = isRom;
        Device = device;
    }

    public uint Start { get; }

    public uint Length { get; }

    public string Name { get; }

    public byte[]? Bytes { get; }

    public bool IsRom { get; }

    public IMemoryMapped? Device { get; }

    public ulong EndExclusive => (ulong)Start + Length;

    public static MemoryRegion Ram(uint start, uint length)
    {
        return new MemoryRegion(start, length, FormatName("RAM", start, length), new byte[(int)length], false, null);
    }

    public static MemoryRegion Rom(uint start, byte[] bytes)
    {
        return new MemoryRegion(start, (uint)bytes.Length, FormatName("ROM", start, (uint)bytes.Length), bytes, true, null);
    }

    public static MemoryRegion MappedDevice(uint start, uint length, IMemoryMapped device)
    {
        var name = $"urządzenie {device.Name} {FormatRange(start, length)}";
        return new MemoryRegion(start, length, name, null, false, device);
    }

    public bool Contains(uint address)
    {
        return address >= Start && (ulong)address < EndExclusive;
    }

    private static string FormatName(string kind, uint start, uint length)
    {
        return $"{kind} {FormatRange(start, length)}";
    }

    private static string FormatRange(uint start, uint length)
    {
        var end = (ulong)start + length - 1;
        return $"0x{start:X6}–0x{end:X6}";
    }
}
