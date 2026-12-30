namespace WpfApp4.Emu.Cpu.I80386;

internal readonly struct DecodedBlockInstruction
{
    public DecodedBlockInstruction(uint eip, int pageOffset, DecodedInsn instruction)
    {
        Eip = eip;
        PageOffset = pageOffset;
        Instruction = instruction;
    }

    public uint Eip { get; }
    public int PageOffset { get; }
    public DecodedInsn Instruction { get; }
}

internal readonly record struct DecodedBlockMetadata(
    uint StartEip,
    uint LinearPage,
    uint PhysicalPage,
    byte ModeTag,
    int InstructionCount,
    int TotalBaseCycles);

public sealed partial class Cpu80386
{
    private const int DecodedBlockMaxInstructions = 16;
    private const int CodePageSize = 4096;

    internal bool TryBuildDecodedBlock(
        ReadOnlySpan<byte> mappedCodePage,
        int pageOffset,
        uint startEip,
        uint csLimit,
        byte modeTag,
        uint linearPage,
        uint physicalPage,
        Span<DecodedBlockInstruction> destination,
        out DecodedBlockMetadata metadata)
    {
        metadata = default;
        var pageLength = Math.Min(mappedCodePage.Length, CodePageSize);
        if ((uint)pageOffset >= (uint)pageLength || destination.IsEmpty || startEip > csLimit)
            return false;

        var count = 0;
        var totalBaseCycles = 0;
        var eip = startEip;
        var offset = pageOffset;
        var maxInstructions = Math.Min(destination.Length, DecodedBlockMaxInstructions);
        while (count < maxInstructions && offset < pageLength && eip <= csLimit)
        {
            ulong raw8 = 0;
            var csAvailable = (ulong)csLimit - eip + 1UL;
            var availableByPage = Math.Min(sizeof(ulong), pageLength - offset);
            var available = (int)Math.Min((ulong)availableByPage, csAvailable);
            for (var i = 0; i < available; i++)
                raw8 |= (ulong)mappedCodePage[offset + i] << (i * 8);

            var decoded = default(DecodedInsn);
            if (!TryPopulateDecodeCache(raw8, modeTag, ref decoded)
                || decoded.Length > available
                || decoded.ExecKind == (byte)FastOp.Fallback
                || !IsDecodedBlockInstructionSupported(in decoded)
                || (ulong)eip + decoded.Length - 1UL > csLimit)
                break;

            destination[count++] = new(eip, offset, decoded);
            totalBaseCycles += decoded.BaseCycles;

            var nextEip = unchecked(eip + decoded.Length);
            if (nextEip <= eip)
                break;
            eip = nextEip;
            offset += decoded.Length;
        }

        if (count == 0)
            return false;

        metadata = new(startEip, linearPage, physicalPage, modeTag, count, totalBaseCycles);
        return true;
    }

    internal static bool IsDecodedBlockInstructionSupported(in DecodedInsn instruction)
    {
        var raw = instruction.RawBytes;
        var prefixOffset = 0;
        while (prefixOffset < instruction.Length)
        {
            var value = (byte)(raw >> (prefixOffset * 8));
            if (value == 0x66)
            {
                prefixOffset++;
                continue;
            }
            if (value is 0x67 or 0x26 or 0x2E or 0x36 or 0x3E or 0x64 or 0x65 or 0xF0 or 0xF2 or 0xF3)
                return false;
            break;
        }

        return (FastOp)instruction.ExecKind switch
        {
            FastOp.Nop or
            FastOp.MovRegImm8 or FastOp.MovRegImm16 or FastOp.MovRegImm32 or
            FastOp.MovRegReg8 or FastOp.MovRegReg16 or FastOp.MovRegReg32 or
            FastOp.IncReg8 or FastOp.IncReg16 or FastOp.IncReg32 or
            FastOp.DecReg8 or FastOp.DecReg16 or FastOp.DecReg32 => true,
            FastOp.AluRegReg8 or FastOp.AluRegReg16 or FastOp.AluRegReg32 or
            FastOp.AluRegImm8 or FastOp.AluRegImm16 or FastOp.AluRegImm32
                => (instruction.Aux & 0x0F) is 0 or 1 or 4 or 5 or 6 or 7 or 8,
            _ => false
        };
    }
}
