namespace WpfApp4.Emu.Cpu.I80386;

internal readonly record struct DecodedBlockCacheKey(
    uint LinearPage,
    uint PhysicalPage,
    uint StartEip,
    uint CsBase,
    uint CsLimit,
    byte ModeTag,
    bool DefaultOperand32,
    bool DefaultAddress32,
    bool PagingEnabled,
    bool User,
    bool A20Enabled);

/// <summary>
/// Fixed-size predecode cache. Callers must resolve the current code mapping and verify fetch permissions before lookup.
/// Every hit then compares every instruction byte against the currently mapped page.
/// </summary>
internal sealed class DecodedBlockCache
{
    private const int Capacity = 64;
    private const int MaxInstructions = 16;
    private const int CodePageSize = 4096;

    private readonly DecodedBlockCacheKey[] _keys = new DecodedBlockCacheKey[Capacity];
    private readonly DecodedBlockInstruction[] _instructions = new DecodedBlockInstruction[Capacity * MaxInstructions];
    private readonly byte[] _counts = new byte[Capacity];
    private readonly int[] _baseCycles = new int[Capacity];
    private readonly bool[] _valid = new bool[Capacity];

    public long Hits { get; private set; }
    public long Misses { get; private set; }
    public long Collisions { get; private set; }
    public long Evictions { get; private set; }
    public long ByteMismatches { get; private set; }

    public bool TryGet(
        in DecodedBlockCacheKey key,
        ReadOnlySpan<byte> mappedCodePage,
        Span<DecodedBlockInstruction> destination,
        out DecodedBlockMetadata metadata)
    {
        metadata = default;
        var slot = GetSlot(key);
        if (!_valid[slot])
        {
            Misses++;
            return false;
        }
        if (_keys[slot] != key)
        {
            Collisions++;
            Misses++;
            return false;
        }

        var count = _counts[slot];
        if (destination.Length < count)
        {
            Misses++;
            return false;
        }

        var cached = _instructions.AsSpan(slot * MaxInstructions, count);
        if (!TryValidateBytes(mappedCodePage, cached, out _))
        {
            ByteMismatches++;
            Misses++;
            return false;
        }

        cached.CopyTo(destination);
        metadata = new(cached[0].Eip, key.LinearPage, key.PhysicalPage, key.ModeTag, count, _baseCycles[slot]);
        Hits++;
        return true;
    }

    public bool TryStore(
        in DecodedBlockCacheKey key,
        in DecodedBlockMetadata metadata,
        ReadOnlySpan<byte> mappedCodePage,
        ReadOnlySpan<DecodedBlockInstruction> block)
    {
        if (block.IsEmpty || block.Length > MaxInstructions
            || metadata.InstructionCount != block.Length
            || metadata.StartEip != key.StartEip
            || metadata.StartEip != block[0].Eip
            || metadata.LinearPage != key.LinearPage
            || metadata.PhysicalPage != key.PhysicalPage
            || metadata.ModeTag != key.ModeTag
            || !TryValidateBytes(mappedCodePage, block, out var totalBaseCycles)
            || metadata.TotalBaseCycles != totalBaseCycles)
            return false;

        var slot = GetSlot(key);
        if (_valid[slot])
            Evictions++;

        _keys[slot] = key;
        block.CopyTo(_instructions.AsSpan(slot * MaxInstructions, MaxInstructions));
        _counts[slot] = (byte)block.Length;
        _baseCycles[slot] = totalBaseCycles;
        _valid[slot] = true;
        return true;
    }

    private static bool TryValidateBytes(
        ReadOnlySpan<byte> mappedCodePage,
        ReadOnlySpan<DecodedBlockInstruction> block,
        out int totalBaseCycles)
    {
        totalBaseCycles = 0;
        var pageLength = Math.Min(mappedCodePage.Length, CodePageSize);
        var previousEnd = -1;
        foreach (ref readonly var item in block)
        {
            var instruction = item.Instruction;
            var offset = item.PageOffset;
            if (instruction.Length == 0 || instruction.Length > sizeof(ulong) || offset < 0 || offset < previousEnd
                || offset > pageLength - instruction.Length)
                return false;

            for (var byteIndex = 0; byteIndex < instruction.Length; byteIndex++)
                if (mappedCodePage[offset + byteIndex] != (byte)(instruction.RawBytes >> (byteIndex * 8)))
                    return false;

            previousEnd = offset + instruction.Length;
            totalBaseCycles += instruction.BaseCycles;
        }

        return true;
    }

    private static int GetSlot(in DecodedBlockCacheKey key)
        => (int)(((key.PhysicalPage >> 12) ^ key.LinearPage ^ key.StartEip) & (Capacity - 1));
}
