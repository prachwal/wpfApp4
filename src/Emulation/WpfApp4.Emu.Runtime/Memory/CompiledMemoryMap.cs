using System.Threading;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Runtime.Memory;

public sealed class CompiledMemoryMap : IBus
{
    internal const uint AddressSpaceSize = 1u << 24;

    private const int PageSize = 256;
    private const int PageCount = 1 << 16;

    private readonly PageRoute[] _pages = new PageRoute[PageCount];
    private long _unmappedReads;
    private long _romWritesIgnored;

    internal CompiledMemoryMap(MemoryRegion[] regions)
    {
        foreach (var region in regions)
        {
            AddRegion(region);
        }
    }

    public long UnmappedReads => Interlocked.Read(ref _unmappedReads);

    public long RomWritesIgnored => Interlocked.Read(ref _romWritesIgnored);

    public byte Read(uint address)
    {
        if (!TryGetRegion(address, out var region))
        {
            Interlocked.Increment(ref _unmappedReads);
            return 0xFF;
        }

        if (region.Device is not null)
        {
            return region.Device.Read(address - region.Start);
        }

        return region.Bytes![(int)(address - region.Start)];
    }

    public void Write(uint address, byte value)
    {
        if (!TryGetRegion(address, out var region))
        {
            return;
        }

        if (region.Device is not null)
        {
            region.Device.Write(address - region.Start, value);
        }
        else if (region.IsRom)
        {
            Interlocked.Increment(ref _romWritesIgnored);
        }
        else
        {
            region.Bytes![(int)(address - region.Start)] = value;
        }
    }

    public ReadOnlySpan<byte> Peek(uint start, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        if (length == 0)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        var endExclusive = (ulong)start + (uint)length;
        if (endExclusive > AddressSpaceSize || !TryGetRegion(start, out var region) || endExclusive > region.EndExclusive || region.Device is not null)
        {
            throw new MemoryMapException("Peek wymaga ciągłego, bezpośrednio mapowanego regionu RAM lub ROM.");
        }

        return region.Bytes!.AsSpan((int)(start - region.Start), length);
    }

    private void AddRegion(MemoryRegion region)
    {
        var firstPage = region.Start >> 8;
        var lastPage = (uint)((region.EndExclusive - 1) >> 8);

        for (var pageIndex = firstPage; pageIndex <= lastPage; pageIndex++)
        {
            ref var page = ref _pages[pageIndex];
            if (page.RegionsByOffset is not null)
            {
                FillPage(page.RegionsByOffset, pageIndex, region);
            }
            else if (page.Region is null)
            {
                page.Region = region;
            }
            else
            {
                var regionsByOffset = new MemoryRegion?[PageSize];
                FillPage(regionsByOffset, pageIndex, page.Region);
                FillPage(regionsByOffset, pageIndex, region);
                page.Region = null;
                page.RegionsByOffset = regionsByOffset;
            }
        }
    }

    private bool TryGetRegion(uint address, out MemoryRegion region)
    {
        if (address < AddressSpaceSize)
        {
            var page = _pages[address >> 8];
            var found = page.RegionsByOffset is null
                ? page.Region
                : page.RegionsByOffset[address & 0xFF];
            if (found is not null && found.Contains(address))
            {
                region = found;
                return true;
            }
        }

        region = null!;
        return false;
    }

    private static void FillPage(MemoryRegion?[] slots, uint pageIndex, MemoryRegion region)
    {
        var pageStart = pageIndex << 8;
        var start = Math.Max(region.Start, pageStart);
        var endExclusive = Math.Min(region.EndExclusive, (ulong)pageStart + PageSize);

        for (var address = start; (ulong)address < endExclusive; address++)
        {
            slots[address & 0xFF] = region;
        }
    }

    private struct PageRoute
    {
        public MemoryRegion? Region;

        public MemoryRegion?[]? RegionsByOffset;
    }
}

public sealed class MemoryMapException : InvalidOperationException
{
    public MemoryMapException()
    {
    }

    public MemoryMapException(string message)
        : base(message)
    {
    }

    public MemoryMapException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
