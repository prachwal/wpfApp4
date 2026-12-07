using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80386;

internal enum Cpu80386SegmentRegister : sbyte { None = -1, ES, CS, SS, DS, FS, GS }
internal enum Cpu80386RepeatPrefix : byte { None, Repne, Repe }
internal readonly record struct Cpu80386RepeatContinuation(
    ushort Opcode, bool OperandSize32, bool AddressSize32, Cpu80386SegmentRegister SegmentOverride,
    Cpu80386RepeatPrefix RepeatPrefix, bool LockPrefix, uint StartEip, uint NextEip);

internal readonly record struct Cpu80386RmOperand(
    byte ModRm, bool IsRegister, int RegisterIndex, Cpu80386SegmentRegister Segment, uint Offset,
    bool UsesStackPointerBase = false)
{
    public int Reg => (ModRm >> 3) & 7;
}

/// <summary>Decode-time #GP(0); Step supplies real-mode exception delivery.</summary>
internal sealed class Cpu80386DecodeFaultException(string message, ushort errorCode = 0) : Cpu80386FaultException(13, message, errorCode);

/// <summary>
/// Per-instruction cursor; decoding never commits EIP or executes an opcode. New cursors reset prefixes.
/// Intel 80386 PRM 17.1, 17.2 tables 17-2/3/4 and 14.7 (15-byte/segment limits).
/// https://pdos.csail.mit.edu/6.828/2016/readings/i386/s17_02.htm
/// https://www.read.seas.harvard.edu/~kohler/class/aosref/i386/s17_01.htm
/// </summary>
internal struct Cpu80386Decoder
{
    private readonly Cpu80386State _state;
    private readonly IWideBus _bus;
    private readonly byte[]? _pageBuffer;
    private readonly uint _codeBase;
    private readonly ulong _maxOffset;
    private ulong _offset;

    public ushort Opcode { get; private set; }
    public bool OperandSize32 { get; private set; }
    public bool AddressSize32 { get; private set; }
    public Cpu80386SegmentRegister SegmentOverride { get; private set; }
    public Cpu80386RepeatPrefix RepeatPrefix { get; private set; }
    public bool LockPrefix { get; private set; }
    public bool HasDecodedModRm { get; private set; }
    public byte ModRmByte { get; private set; }
    public int ModRmReg { get; private set; }
    public int BytesRead => (int)(_offset - StartEip);
    public uint NextEip => unchecked((uint)_offset);
    public uint StartEip { get; private set; }
    public void SetNextEip(uint value) => _offset = OperandSize32 ? value : (_offset & 0xFFFF0000UL) | (ushort)value;
    public void SetNextEipExact(uint value) => _offset = value;

    public Cpu80386Decoder(Cpu80386State state, IWideBus bus, Cpu80386RepeatContinuation? continuation = null)
    {
        if (!TryDecode(state, bus, continuation, out this, out var message, out var errorCode))
            throw new Cpu80386DecodeFaultException(message!, errorCode);
    }

    private Cpu80386Decoder(Cpu80386State state, IWideBus bus, Cpu80386SegmentCache code, Cpu80386RepeatContinuation saved)
    {
        _state = state;
        _bus = bus;
        _pageBuffer = null;
        _codeBase = code.Base;
        _maxOffset = Math.Min((ulong)code.Limit, (ulong)saved.StartEip + 14UL);
        _offset = saved.NextEip;
        Opcode = saved.Opcode;
        OperandSize32 = saved.OperandSize32;
        AddressSize32 = saved.AddressSize32;
        SegmentOverride = saved.SegmentOverride;
        RepeatPrefix = saved.RepeatPrefix;
        LockPrefix = saved.LockPrefix;
        HasDecodedModRm = false;
        ModRmByte = 0;
        ModRmReg = 0;
        StartEip = saved.StartEip;
    }

    internal static bool IsSimpleOpcode(byte value) => PrefixKinds[value] == 0 && value != 0x0F;

    internal Cpu80386Decoder(
        Cpu80386State state,
        IWideBus bus,
        byte[]? pageBuffer,
        uint codeBase,
        ulong maxOffset,
        uint startEip,
        ulong offset,
        ushort opcode,
        bool operandSize32,
        bool addressSize32)
    {
        _state = state;
        _bus = bus;
        _pageBuffer = pageBuffer;
        _codeBase = codeBase;
        _maxOffset = maxOffset;
        _offset = offset;
        StartEip = startEip;
        Opcode = opcode;
        OperandSize32 = operandSize32;
        AddressSize32 = addressSize32;
        SegmentOverride = Cpu80386SegmentRegister.None;
        RepeatPrefix = Cpu80386RepeatPrefix.None;
        LockPrefix = false;
        HasDecodedModRm = false;
        ModRmByte = 0;
        ModRmReg = 0;
    }

    private static readonly byte[] PrefixKinds = CreatePrefixKinds();

    private static byte[] CreatePrefixKinds()
    {
        var table = new byte[256];
        table[0x66] = 1;
        table[0x67] = 2;
        table[0x26] = 3;
        table[0x2E] = 4;
        table[0x36] = 5;
        table[0x3E] = 6;
        table[0x64] = 7;
        table[0x65] = 8;
        table[0xF0] = 9;
        table[0xF2] = 10;
        table[0xF3] = 11;
        return table;
    }

    public static bool TryDecodeFromFirstByte(
        Cpu80386State state,
        IWideBus bus,
        byte[]? pageBuffer,
        uint fetchBase,
        uint codeLimit,
        bool codeDefault32Bit,
        uint startEip,
        byte firstByte,
        out Cpu80386Decoder decoder,
        out string? faultMessage,
        out ushort faultErrorCode)
    {
        var offset = (ulong)startEip + 1UL;
        var maxOffset = Math.Min((ulong)codeLimit, (ulong)startEip + 14UL);
        // PRM 17.1: real/V86 defaults are 16-bit; protected-mode defaults come from CS.D.
        var default32 = (state.CR0 & 1) != 0 && (state.SystemEflags & 0x20000) == 0 && codeDefault32Bit;
        var operandSize32 = default32;
        var addressSize32 = default32;
        var segmentOverride = Cpu80386SegmentRegister.None;
        var repeatPrefix = Cpu80386RepeatPrefix.None;
        var lockPrefix = false;
        var value = firstByte;
        while (true)
        {
            var prefixKind = PrefixKinds[value];
            if (prefixKind == 0)
            {
                ushort opcode;
                if (value == 0x0F)
                {
                    if (offset > maxOffset)
                    {
                        decoder = new Cpu80386Decoder(state, bus, pageBuffer, fetchBase, maxOffset, offset, startEip, 0, operandSize32, addressSize32, segmentOverride, repeatPrefix, lockPrefix);
                        decoder.DescribeFetchFault(out faultMessage, out faultErrorCode);
                        return false;
                    }
                    var extAddr = unchecked(fetchBase + (uint)offset++);
                    opcode = (ushort)(0x0F00 | (pageBuffer is not null ? pageBuffer[(int)extAddr] : bus.Read(extAddr)));
                }
                else
                {
                    opcode = value;
                }
                decoder = new Cpu80386Decoder(state, bus, pageBuffer, fetchBase, maxOffset, offset, startEip, opcode, operandSize32, addressSize32, segmentOverride, repeatPrefix, lockPrefix);
                faultMessage = null;
                faultErrorCode = 0;
                return true;
            }
            switch (prefixKind)
            {
                case 1: operandSize32 = !default32; break;
                case 2: addressSize32 = !default32; break;
                case 3: segmentOverride = Cpu80386SegmentRegister.ES; break;
                case 4: segmentOverride = Cpu80386SegmentRegister.CS; break;
                case 5: segmentOverride = Cpu80386SegmentRegister.SS; break;
                case 6: segmentOverride = Cpu80386SegmentRegister.DS; break;
                case 7: segmentOverride = Cpu80386SegmentRegister.FS; break;
                case 8: segmentOverride = Cpu80386SegmentRegister.GS; break;
                case 9: lockPrefix = true; break;
                case 10: repeatPrefix = Cpu80386RepeatPrefix.Repne; break;
                case 11: repeatPrefix = Cpu80386RepeatPrefix.Repe; break;
            }
            if (offset > maxOffset)
            {
                decoder = new Cpu80386Decoder(state, bus, pageBuffer, fetchBase, maxOffset, offset, startEip, 0, operandSize32, addressSize32, segmentOverride, repeatPrefix, lockPrefix);
                decoder.DescribeFetchFault(out faultMessage, out faultErrorCode);
                return false;
            }
            var nextAddr = unchecked(fetchBase + (uint)offset++);
            value = pageBuffer is not null ? pageBuffer[(int)nextAddr] : bus.Read(nextAddr);
        }
    }

    public static bool TryDecode(
        Cpu80386State state,
        IWideBus bus,
        Cpu80386RepeatContinuation? continuation,
        out Cpu80386Decoder decoder,
        out string? faultMessage,
        out ushort faultErrorCode)
    {
        ref readonly var code = ref state.SegmentCaches[1];
        if (continuation is { } saved)
        {
            decoder = new Cpu80386Decoder(state, bus, code, saved);
            faultMessage = null;
            faultErrorCode = 0;
            return true;
        }
        if (!code.Valid || (code.AccessRights & 0x18) != 0x18)
        {
            decoder = default;
            faultMessage = "CS nie wskazuje obecnego segmentu kodu.";
            faultErrorCode = (ushort)(code.Selector & 0xFFFC);
            return false;
        }
        var startEip = state.EIP;
        var offset = (ulong)startEip;
        var maxOffset = Math.Min((ulong)code.Limit, offset + 14UL);
        var codeBase = code.Base;
        // PRM 17.1: real/V86 defaults are 16-bit; protected-mode defaults come from CS.D.
        var default32 = (state.CR0 & 1) != 0 && (state.SystemEflags & 0x20000) == 0 && code.Default32Bit;
        var operandSize32 = default32;
        var addressSize32 = default32;
        var segmentOverride = Cpu80386SegmentRegister.None;
        var repeatPrefix = Cpu80386RepeatPrefix.None;
        var lockPrefix = false;
        while (true)
        {
            if (offset > maxOffset)
            {
                decoder = new Cpu80386Decoder(state, bus, null, codeBase, maxOffset, offset, startEip, 0, operandSize32, addressSize32, segmentOverride, repeatPrefix, lockPrefix);
                decoder.DescribeFetchFault(out faultMessage, out faultErrorCode);
                return false;
            }
            var value = bus.Read(unchecked(codeBase + (uint)offset++));
            var prefixKind = PrefixKinds[value];
            if (prefixKind == 0)
            {
                ushort opcode;
                if (value == 0x0F)
                {
                    if (offset > maxOffset)
                    {
                        decoder = new Cpu80386Decoder(state, bus, null, codeBase, maxOffset, offset, startEip, 0, operandSize32, addressSize32, segmentOverride, repeatPrefix, lockPrefix);
                        decoder.DescribeFetchFault(out faultMessage, out faultErrorCode);
                        return false;
                    }
                    opcode = (ushort)(0x0F00 | bus.Read(unchecked(codeBase + (uint)offset++)));
                }
                else
                {
                    opcode = value;
                }
                decoder = new Cpu80386Decoder(state, bus, null, codeBase, maxOffset, offset, startEip, opcode, operandSize32, addressSize32, segmentOverride, repeatPrefix, lockPrefix);
                faultMessage = null;
                faultErrorCode = 0;
                return true;
            }
            switch (prefixKind)
            {
                case 1: operandSize32 = !default32; break;
                case 2: addressSize32 = !default32; break;
                case 3: segmentOverride = Cpu80386SegmentRegister.ES; break;
                case 4: segmentOverride = Cpu80386SegmentRegister.CS; break;
                case 5: segmentOverride = Cpu80386SegmentRegister.SS; break;
                case 6: segmentOverride = Cpu80386SegmentRegister.DS; break;
                case 7: segmentOverride = Cpu80386SegmentRegister.FS; break;
                case 8: segmentOverride = Cpu80386SegmentRegister.GS; break;
                case 9: lockPrefix = true; break;
                case 10: repeatPrefix = Cpu80386RepeatPrefix.Repne; break;
                case 11: repeatPrefix = Cpu80386RepeatPrefix.Repe; break;
            }
        }
    }

    private Cpu80386Decoder(
        Cpu80386State state,
        IWideBus bus,
        byte[]? pageBuffer,
        uint codeBase,
        ulong maxOffset,
        ulong offset,
        uint startEip,
        ushort opcode,
        bool operandSize32,
        bool addressSize32,
        Cpu80386SegmentRegister segmentOverride,
        Cpu80386RepeatPrefix repeatPrefix,
        bool lockPrefix)
    {
        _state = state;
        _bus = bus;
        _pageBuffer = pageBuffer;
        _codeBase = codeBase;
        _maxOffset = maxOffset;
        _offset = offset;
        StartEip = startEip;
        Opcode = opcode;
        OperandSize32 = operandSize32;
        AddressSize32 = addressSize32;
        SegmentOverride = segmentOverride;
        RepeatPrefix = repeatPrefix;
        LockPrefix = lockPrefix;
        HasDecodedModRm = false;
        ModRmReg = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte ReadByte()
    {
        if (_offset > _maxOffset) ThrowFetchFault();
        var addr = unchecked(_codeBase + (uint)_offset++);
        return _pageBuffer is not null ? _pageBuffer[(int)addr] : _bus.Read(addr);
    }

    private void DescribeFetchFault(out string message, out ushort errorCode)
    {
        var code = _state.SegmentCaches[1];
        if (_offset - StartEip >= 15)
        {
            message = "Rozkaz 80386 przekracza 15 bajtów.";
            errorCode = 0;
            return;
        }
        if (!code.Valid || (code.AccessRights & 0x18) != 0x18)
        {
            message = "CS nie wskazuje obecnego segmentu kodu.";
            errorCode = (ushort)(code.Selector & 0xFFFC);
            return;
        }
        message = "Pobranie rozkazu przekracza limit CS.";
        errorCode = (ushort)(code.Selector & 0xFFFC);
    }

    private void ThrowFetchFault()
    {
        DescribeFetchFault(out var message, out var errorCode);
        throw new Cpu80386DecodeFaultException(message, errorCode);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort ReadWord()
    {
        if (_offset + 1 <= _maxOffset)
        {
            var addr = unchecked(_codeBase + (uint)_offset);
            _offset += 2;
            return _pageBuffer is not null
                ? BinaryPrimitives.ReadUInt16LittleEndian(_pageBuffer.AsSpan((int)addr, 2))
                : _bus.ReadWord(addr);
        }
        var low = ReadByte();
        return (ushort)(low | (ReadByte() << 8));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint ReadDword()
    {
        if (_offset + 3 <= _maxOffset)
        {
            var addr = unchecked(_codeBase + (uint)_offset);
            _offset += 4;
            return _pageBuffer is not null
                ? BinaryPrimitives.ReadUInt32LittleEndian(_pageBuffer.AsSpan((int)addr, 4))
                : _bus.ReadDword(addr);
        }
        var low = ReadWord();
        return low | ((uint)ReadWord() << 16);
    }

    public uint ReadImmediate() => OperandSize32 ? ReadDword() : ReadWord();
    public uint ReadAddress() => AddressSize32 ? ReadDword() : ReadWord();
    public byte PeekByte()
    {
        var addr = unchecked(_codeBase + (uint)_offset);
        return _pageBuffer is not null ? _pageBuffer[(int)addr] : _bus.Read(addr);
    }
    public Cpu80386RepeatContinuation CaptureRepeatContinuation() => new(
        Opcode, OperandSize32, AddressSize32, SegmentOverride, RepeatPrefix, LockPrefix, StartEip, NextEip);

    public Cpu80386RmOperand DecodeModRm()
    {
        var modrm = ReadByte();
        HasDecodedModRm = true;
        ModRmByte = modrm;
        ModRmReg = (modrm >> 3) & 7;
        var mod = modrm >> 6;
        var rm = modrm & 7;
        if (mod == 3) return new(modrm, true, rm, Cpu80386SegmentRegister.None, 0);

        uint offset;
        Cpu80386SegmentRegister segment;
        var usesStackPointerBase = false;
        if (AddressSize32)
        {
            uint index = 0;
            var baseRegister = rm;
            if (rm == 4)
            {
                var sib = ReadByte();
                baseRegister = sib & 7;
                var indexRegister = (sib >> 3) & 7;
                if (indexRegister != 4) index = unchecked(GetReg32(indexRegister) << (sib >> 6));
            }
            if (mod == 0 && baseRegister == 5)
            {
                offset = unchecked(index + ReadDword());
                segment = Cpu80386SegmentRegister.DS;
            }
            else
            {
                offset = unchecked(GetReg32(baseRegister) + index);
                segment = baseRegister is 4 or 5 ? Cpu80386SegmentRegister.SS : Cpu80386SegmentRegister.DS;
                usesStackPointerBase = baseRegister == 4;
            }
            if (mod == 1) offset = unchecked(offset + (uint)(sbyte)ReadByte());
            else if (mod == 2) offset = unchecked(offset + ReadDword());
        }
        else
        {
            if (mod == 0 && rm == 6)
            {
                offset = ReadWord();
                segment = Cpu80386SegmentRegister.DS;
            }
            else
            {
                offset = rm switch
                {
                    0 => (uint)(_state.BX + _state.SI), 1 => (uint)(_state.BX + _state.DI),
                    2 => (uint)(_state.BP + _state.SI), 3 => (uint)(_state.BP + _state.DI),
                    4 => _state.SI, 5 => _state.DI, 6 => _state.BP, _ => _state.BX
                };
                segment = rm is 2 or 3 or 6 ? Cpu80386SegmentRegister.SS : Cpu80386SegmentRegister.DS;
                if (mod == 1) offset = unchecked(offset + (uint)(sbyte)ReadByte());
                else if (mod == 2) offset = unchecked(offset + ReadWord());
                offset = unchecked((ushort)offset);
            }
        }
        // Return an effective offset, not an operand read: segment checks/paging are applied on access later.
        return new(modrm, false, 0, SegmentOverride == Cpu80386SegmentRegister.None ? segment : SegmentOverride, offset, usesStackPointerBase);
    }

    private uint GetReg32(int register) => _state.Gpr[register];
}
