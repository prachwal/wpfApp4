using System.Numerics;
using WpfApp4.Emu.Abstractions;

using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Cpu.M68020;

/// <summary>Instruction-level Motorola MC68EC020 core extending <see cref="Cpu68000"/>.</summary>
public class Cpu68020 : Cpu68000
{
    public Cpu68020(IBus bus) : base(bus, M68kCpuModel.Mc68ec020) { }
    protected Cpu68020(IBus bus, M68kCpuModel model) : base(bus, model) { }

    protected virtual uint CacrReadMask => CacrEnable | CacrFreeze;
    protected override bool TryExecuteExtended(ushort opcode, out int cycles)
    {
        if ((opcode & 0xFFF8) == 0x49C0) // EXTB.L Dn
        {
            var reg = opcode & 7;
            var value = (uint)(int)(sbyte)_dataAddress[reg];
            _dataAddress[reg] = value;
            SetLogicFlags(value, 4);
            cycles = 4;
            return true;
        }

        if ((opcode & 0xFFF8) == 0x4808) // LINK.L An,#d32
        {
            var register = opcode & 7;
            PushLong(_dataAddress[8 + register]);
            _dataAddress[8 + register] = _dataAddress[15];
            _dataAddress[15] = unchecked(_dataAddress[15] + FetchExtensionLong());
            SyncStackPointer();
            cycles = 24;
            return true;
        }

        if (opcode == 0x4E74) // RTD #d16
        {
            var displacement = (int)(short)FetchExtensionWord();
            var exceptionCyclesAtEntry = _exceptionCycles;
            var returnPc = PopLong();
            if (_exceptionCycles != exceptionCyclesAtEntry)
            {
                cycles = 16;
                return true;
            }
            _dataAddress[15] = unchecked(_dataAddress[15] + (uint)displacement);
            SyncStackPointer();
            SetPcAndPrefetch(returnPc);
            cycles = 16;
            return true;
        }

        if (opcode is 0x4E7A or 0x4E7B) // MOVEC Rc,Rn / MOVEC Rn,Rc
        {
            return ExecuteMovec(opcode, out cycles);
        }

        if ((opcode & 0xF0F8) == 0x50F8 && (opcode & 7) is 2 or 3 or 4) // TRAPcc
        {
            var opmode = opcode & 7;
            if (opmode == 2) _ = FetchExtensionWord();
            else if (opmode == 3) _ = FetchExtensionLong();
            if (TestCondition((opcode >> 8) & 15))
            {
                RaiseException(7);
                cycles = 34;
            }
            else cycles = 4;
            return true;
        }

        if ((opcode & 0xF1C0) == 0x4100) // CHK.L <ea>,Dn
        {
            var mode = (opcode >> 3) & 7;
            var register = opcode & 7;
            if (!IsDataSource(mode, register)) { cycles = 0; return false; }
            var exceptionCyclesAtEntry = _exceptionCycles;
            var bound = (int)ReadEffectiveAddress(mode, register, 4);
            if (_exceptionCycles != exceptionCyclesAtEntry)
            {
                cycles = 4 + EffectiveAddressCycles(mode, register, 4);
                return true;
            }

            var data = (int)_dataAddress[(opcode >> 9) & 7];
            _sr = (ushort)(_sr & ~(NegativeFlag | ZeroFlag | OverflowFlag | CarryFlag));
            if (data < 0)
            {
                SetFlag(NegativeFlag, true);
                RaiseException(6);
                cycles = 40 + EffectiveAddressCycles(mode, register, 4);
            }
            else if (data > bound)
            {
                RaiseException(6);
                cycles = 40 + EffectiveAddressCycles(mode, register, 4);
            }
            else cycles = 12 + EffectiveAddressCycles(mode, register, 4);
            return true;
        }

        if ((opcode & 0xFFC0) == 0x4C00) // MULU.L / MULS.L
        {
            return ExecuteMulLong(opcode, out cycles);
        }

        if ((opcode & 0xFFC0) == 0x4C40) // DIVU.L / DIVS.L / DIVUL.L / DIVSL.L
        {
            return ExecuteDivLong(opcode, out cycles);
        }

        if ((opcode & 0xF9C0) == 0x00C0 && ((opcode >> 9) & 3) is 0 or 1 or 2) // CHK2 / CMP2
        {
            return ExecuteChk2Cmp2(opcode, out cycles);
        }

        if ((opcode & 0xF9C0) == 0x08C0 && ((opcode >> 9) & 3) is 1 or 2 or 3) // CAS
        {
            return ExecuteCas(opcode, out cycles);
        }

        if ((opcode & 0xF1F0) == 0x8140) // PACK
        {
            return ExecutePackUnpk(opcode, isPack: true, out cycles);
        }

        if ((opcode & 0xF1F0) == 0x8180) // UNPK
        {
            return ExecutePackUnpk(opcode, isPack: false, out cycles);
        }

        cycles = 0;
        return false;
    }

    private bool ExecuteMovec(ushort opcode, out int cycles)
    {
        if (!IsSupervisorMode)
        {
            RaiseException(8);
            cycles = 34;
            return true;
        }
        var ext = FetchExtensionWord();
        var regIndex = (ext >> 12) & 0xF;
        var rc = ext & 0x0FFF;
        var toControl = opcode == 0x4E7B;

        if (toControl)
        {
            var value = _dataAddress[regIndex];
            switch (rc)
            {
                case 0x000: _sfc = (byte)(value & 7); break;
                case 0x001: _dfc = (byte)(value & 7); break;
                case 0x002: WriteCacr(value); break; // EI/FI latched, CE/CI strobed
                case 0x800: _usp = value; break;
                case 0x801: _vbr = value; break;
                case 0x802: _caar = value; break;
                case 0x803:
                    _msp = value;
                    if (IsMasterMode) _dataAddress[15] = value;
                    break;
                case 0x804:
                    _isp = _ssp = value;
                    if (!IsMasterMode) _dataAddress[15] = value;
                    break;
                default:
                    RaiseException(4);
                    cycles = 34;
                    return true;
            }
        }
        else
        {
            uint value;
            switch (rc)
            {
                case 0x000: value = _sfc; break;
                case 0x001: value = _dfc; break;
                case 0x002: value = _cacr & CacrReadMask; break;
                case 0x800: value = _usp; break;
                case 0x801: value = _vbr; break;
                case 0x802: value = _caar; break;
                case 0x803: value = IsMasterMode ? _dataAddress[15] : _msp; break;
                case 0x804: value = !IsMasterMode ? _dataAddress[15] : _isp; break;
                default:
                    RaiseException(4);
                    cycles = 34;
                    return true;
            }
            _dataAddress[regIndex] = value;
            if (regIndex == 15) SyncStackPointer();
        }
        cycles = 12;
        return true;
    }

    protected override void WriteCacr(uint value)
    {
        if ((value & CacrClearCache) != 0)
        {
            InvalidateInstructionCache();
        }
        else if ((value & CacrClearEntry) != 0 && _icacheTags is not null)
        {
            _icacheTags[(int)((_caar >> 2) & 0x3Fu)] = ICacheInvalid;
        }
        _cacr = value & (CacrEnable | CacrFreeze);
    }

    protected override void InvalidateInstructionCache()
    {
        if (_icacheTags is not null)
        {
            Array.Fill(_icacheTags, ICacheInvalid);
        }
    }

    protected override int ExecuteRte68020()
    {
        for (var iteration = 0; iteration < 8; iteration++)
        {
            var exceptionCyclesAtEntry = _exceptionCycles;
            var stack = _dataAddress[15];
            var status = ReadWord(stack, M68kFunctionCode.SupervisorData);
            var pc = ReadLong(stack + 2, M68kFunctionCode.SupervisorData);
            var formatWord = ReadWord(stack + 6, M68kFunctionCode.SupervisorData);
            if (_exceptionCycles != exceptionCyclesAtEntry) return 20;
            var format = (formatWord >> 12) & 0xF;
            switch (format)
            {
                case 0:
                    _dataAddress[15] = unchecked(stack + 8);
                    SyncStackPointer();
                    ApplyStatusRegister(status);
                    SetPcAndPrefetch(pc);
                    return 20;
                case 1:
                    // Throwaway frame: pop 8 bytes, restore SR (may switch ISP->MSP), and loop.
                    _dataAddress[15] = unchecked(stack + 8);
                    SyncStackPointer();
                    ApplyStatusRegister(status);
                    continue;
                case 2:
                    _dataAddress[15] = unchecked(stack + 12);
                    SyncStackPointer();
                    ApplyStatusRegister(status);
                    SetPcAndPrefetch(pc);
                    return 24;
                case 0xA:
                    _dataAddress[15] = unchecked(stack + 32);
                    SyncStackPointer();
                    ApplyStatusRegister(status);
                    SetPcAndPrefetch(pc);
                    return 36;
                case 0xB:
                    _dataAddress[15] = unchecked(stack + 92);
                    SyncStackPointer();
                    ApplyStatusRegister(status);
                    SetPcAndPrefetch(pc);
                    return 64;
                default:
                    RaiseException(14);
                    return 34;
            }
        }
        RaiseException(14);
        return 34;
    }

    private bool ExecuteMulLong(ushort opcode, out int cycles)
    {
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        if (!IsDataSource(mode, register)) { cycles = 0; return false; }
        var ext = FetchExtensionWord();
        var dl = (ext >> 12) & 7;
        var signed = (ext & 0x0800) != 0;
        var size64 = (ext & 0x0400) != 0;
        var dh = ext & 7;
        var exceptionCyclesAtEntry = _exceptionCycles;
        var source = ReadEffectiveAddress(mode, register, 4);
        if (_exceptionCycles != exceptionCyclesAtEntry)
        {
            cycles = 8 + EffectiveAddressCycles(mode, register, 4);
            return true;
        }

        _sr = (ushort)(_sr & ~(NegativeFlag | ZeroFlag | OverflowFlag | CarryFlag));
        if (signed)
        {
            var prod = (long)(int)_dataAddress[dl] * (int)source;
            if (size64)
            {
                _dataAddress[dl] = (uint)prod;
                _dataAddress[dh] = (uint)(prod >> 32);
                if (prod == 0) SetFlag(ZeroFlag, true);
                if (prod < 0) SetFlag(NegativeFlag, true);
            }
            else
            {
                var low = (uint)prod;
                _dataAddress[dl] = low;
                if (low == 0) SetFlag(ZeroFlag, true);
                if ((low & 0x8000_0000) != 0) SetFlag(NegativeFlag, true);
                if (prod is < int.MinValue or > int.MaxValue) SetFlag(OverflowFlag, true);
            }
        }
        else
        {
            var prod = (ulong)_dataAddress[dl] * source;
            if (size64)
            {
                _dataAddress[dl] = (uint)prod;
                _dataAddress[dh] = (uint)(prod >> 32);
                if (prod == 0) SetFlag(ZeroFlag, true);
                if ((prod & 0x8000_0000_0000_0000ul) != 0) SetFlag(NegativeFlag, true);
            }
            else
            {
                var low = (uint)prod;
                _dataAddress[dl] = low;
                if (low == 0) SetFlag(ZeroFlag, true);
                if ((low & 0x8000_0000) != 0) SetFlag(NegativeFlag, true);
                if (prod > uint.MaxValue) SetFlag(OverflowFlag, true);
            }
        }
        cycles = 44 + EffectiveAddressCycles(mode, register, 4);
        return true;
    }

    private bool ExecuteDivLong(ushort opcode, out int cycles)
    {
        var mode = (opcode >> 3) & 7;
        var register = opcode & 7;
        if (!IsDataSource(mode, register)) { cycles = 0; return false; }
        var ext = FetchExtensionWord();
        var dq = (ext >> 12) & 7;
        var signed = (ext & 0x0800) != 0;
        var size64 = (ext & 0x0400) != 0;
        var dr = ext & 7;
        var exceptionCyclesAtEntry = _exceptionCycles;
        var divisorRaw = ReadEffectiveAddress(mode, register, 4);
        if (_exceptionCycles != exceptionCyclesAtEntry)
        {
            cycles = 8 + EffectiveAddressCycles(mode, register, 4);
            return true;
        }

        if (divisorRaw == 0)
        {
            RaiseException(5);
            cycles = 38 + EffectiveAddressCycles(mode, register, 4);
            return true;
        }

        if (signed)
        {
            var divisor = (int)divisorRaw;
            if (size64)
            {
                var dividend = ((long)_dataAddress[dr] << 32) | _dataAddress[dq];
                if (dividend == long.MinValue && divisor == -1)
                {
                    SetFlag(OverflowFlag, true);
                    SetFlag(CarryFlag, false);
                    cycles = 90 + EffectiveAddressCycles(mode, register, 4);
                    return true;
                }
                var quotient = dividend / divisor;
                var remainder = dividend % divisor;
                if (quotient is < int.MinValue or > int.MaxValue)
                {
                    SetFlag(OverflowFlag, true);
                    SetFlag(CarryFlag, false);
                    cycles = 90 + EffectiveAddressCycles(mode, register, 4);
                    return true;
                }
                if (dr != dq) _dataAddress[dr] = (uint)(int)remainder;
                _dataAddress[dq] = (uint)(int)quotient;
                SetLogicFlags((uint)(int)quotient, 4);
            }
            else
            {
                var dividend = (int)_dataAddress[dq];
                if (dividend == int.MinValue && divisor == -1)
                {
                    SetFlag(OverflowFlag, true);
                    SetFlag(CarryFlag, false);
                    cycles = 56 + EffectiveAddressCycles(mode, register, 4);
                    return true;
                }
                var quotient = dividend / divisor;
                var remainder = dividend % divisor;
                if (dr != dq) _dataAddress[dr] = (uint)remainder;
                _dataAddress[dq] = (uint)quotient;
                SetLogicFlags((uint)quotient, 4);
            }
        }
        else
        {
            if (size64)
            {
                var dividend = ((ulong)_dataAddress[dr] << 32) | _dataAddress[dq];
                var quotient = dividend / divisorRaw;
                var remainder = dividend % divisorRaw;
                if (quotient > uint.MaxValue)
                {
                    SetFlag(OverflowFlag, true);
                    SetFlag(CarryFlag, false);
                    cycles = 90 + EffectiveAddressCycles(mode, register, 4);
                    return true;
                }
                if (dr != dq) _dataAddress[dr] = (uint)remainder;
                _dataAddress[dq] = (uint)quotient;
                SetLogicFlags((uint)quotient, 4);
            }
            else
            {
                var dividend = _dataAddress[dq];
                var quotient = dividend / divisorRaw;
                var remainder = dividend % divisorRaw;
                if (dr != dq) _dataAddress[dr] = remainder;
                _dataAddress[dq] = quotient;
                SetLogicFlags(quotient, 4);
            }
        }
        cycles = (size64 ? 90 : 56) + EffectiveAddressCycles(mode, register, 4);
        return true;
    }

    protected override bool ExecuteBitfield(ushort opcode, out int cycles)
    {
        var op = (opcode >> 8) & 7;
        var mode = (opcode >> 3) & 7;
        var eaReg = opcode & 7;
        var isModify = op is 2 or 4 or 6 or 7;
        if (mode == 1 || mode == 3 || mode == 4) { cycles = 0; return false; }
        if (isModify && mode == 7 && eaReg > 1) { cycles = 0; return false; }
        if (!isModify && mode == 7 && eaReg > 3) { cycles = 0; return false; }

        var ext = FetchExtensionWord();
        var reg = (ext >> 12) & 7;
        var doFlag = (ext & 0x0800) != 0;
        var offset = doFlag ? (int)_dataAddress[(ext >> 6) & 7] : ((ext >> 6) & 31);
        var dwFlag = (ext & 0x0020) != 0;
        var width = dwFlag ? (int)(_dataAddress[ext & 7] & 31) : (ext & 31);
        if (width == 0) width = 32;
        var fieldMask = width == 32 ? 0xFFFF_FFFFu : ((1u << width) - 1u);
        var signMask = 1u << (width - 1);

        uint field;
        uint writeValue = 0;
        if (mode == 0)
        {
            var bitOffset = ((offset % 32) + 32) % 32;
            var regValue = _dataAddress[eaReg];
            var rotated = BitOperations.RotateLeft(regValue, bitOffset);
            field = rotated >> (32 - width);
            if (isModify)
            {
                writeValue = op switch
                {
                    2 => ~field & fieldMask,
                    4 => 0u,
                    6 => fieldMask,
                    _ => _dataAddress[reg] & fieldMask
                };
                var topMask = width == 32 ? 0xFFFF_FFFFu : (0xFFFF_FFFFu << (32 - width));
                var updated = (rotated & ~topMask) | ((writeValue << (32 - width)) & topMask);
                _dataAddress[eaReg] = BitOperations.RotateRight(updated, bitOffset);
            }
            cycles = op == 0 ? 6 : 12;
        }
        else
        {
            M68kFunctionCode? fc = mode == 7 && eaReg is 2 or 3 ? CurrentProgramFunctionCode : null;
            var baseAddr = DecodeEffectiveAddress(mode, eaReg, 1, addressOnly: true);
            var byteOffset = offset >> 3;
            var bitInByte = offset & 7;
            var byteCount = (bitInByte + width + 7) >> 3;
            var firstAddr = unchecked(baseAddr + (uint)byteOffset);
            var exceptionCyclesAtEntry = _exceptionCycles;
            ulong buffer = 0;
            for (var i = 0; i < byteCount; i++)
            {
                buffer = (buffer << 8) | ReadByte(unchecked(firstAddr + (uint)i), fc);
                if (_exceptionCycles != exceptionCyclesAtEntry)
                {
                    cycles = 12 + EffectiveAddressCycles(mode, eaReg, 1);
                    return true;
                }
            }
            var rightShift = (byteCount * 8) - bitInByte - width;
            var mask64 = (ulong)fieldMask;
            field = (uint)((buffer >> rightShift) & mask64);
            if (isModify)
            {
                writeValue = op switch
                {
                    2 => ~field & fieldMask,
                    4 => 0u,
                    6 => fieldMask,
                    _ => _dataAddress[reg] & fieldMask
                };
                var updated = (buffer & ~(mask64 << rightShift)) | (((ulong)writeValue & mask64) << rightShift);
                for (var i = byteCount - 1; i >= 0; i--)
                {
                    WriteByte(unchecked(firstAddr + (uint)i), (byte)updated, fc);
                    updated >>= 8;
                }
            }
            cycles = (op == 0 ? 10 : 14) + EffectiveAddressCycles(mode, eaReg, 1);
        }

        var flagValue = op == 7 ? writeValue : field;
        _sr = (ushort)(_sr & ~(NegativeFlag | ZeroFlag | OverflowFlag | CarryFlag));
        if (flagValue == 0) SetFlag(ZeroFlag, true);
        if ((flagValue & signMask) != 0) SetFlag(NegativeFlag, true);

        switch (op)
        {
            case 1: // BFEXTU
                _dataAddress[reg] = field;
                break;
            case 3: // BFEXTS
                var shift = 32 - width;
                _dataAddress[reg] = (uint)(((int)field << shift) >> shift);
                break;
            case 5: // BFFFO
                if (field == 0) _dataAddress[reg] = unchecked((uint)(offset + width));
                else
                {
                    var leading = BitOperations.LeadingZeroCount(field) - (32 - width);
                    _dataAddress[reg] = unchecked((uint)(offset + leading));
                }
                break;
        }
        return true;
    }

    private bool ExecuteChk2Cmp2(ushort opcode, out int cycles)
    {
        var sizeCode = (opcode >> 9) & 3;
        var size = sizeCode == 0 ? 1 : sizeCode == 1 ? 2 : 4;
        var mode = (opcode >> 3) & 7;
        var reg = opcode & 7;
        // Control addressing modes only: (An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L, (d16,PC), (d8,PC,Xn)
        if (!(mode is 2 or 5 or 6 || (mode == 7 && reg is 0 or 1 or 2 or 3)))
        {
            cycles = 0;
            return false;
        }

        var ext = FetchExtensionWord();
        var isAddress = (ext & 0x8000) != 0;
        var rn = (ext >> 12) & 7;
        var isChk2 = (ext & 0x0800) != 0;
        var exceptionCyclesAtEntry = _exceptionCycles;
        var address = DecodeEffectiveAddress(mode, reg, size);
        if (_exceptionCycles != exceptionCyclesAtEntry)
        {
            cycles = 12 + EffectiveAddressCycles(mode, reg, size);
            return true;
        }

        uint ReadSized(uint addr) => size switch
        {
            1 => ReadByte(addr),
            2 => ReadWord(addr),
            _ => ReadLong(addr)
        };

        var lowRaw = ReadSized(address);
        var highRaw = ReadSized((address + (uint)size) & _addressMask);
        if (_exceptionCycles != exceptionCyclesAtEntry)
        {
            cycles = 12 + EffectiveAddressCycles(mode, reg, size);
            return true;
        }

        uint value, low, high;
        if (isAddress)
        {
            value = _dataAddress[8 + rn];
            low = size switch { 1 => (uint)(int)(sbyte)lowRaw, 2 => (uint)(int)(short)lowRaw, _ => lowRaw };
            high = size switch { 1 => (uint)(int)(sbyte)highRaw, 2 => (uint)(int)(short)highRaw, _ => highRaw };
        }
        else
        {
            var mask = Mask(size);
            value = _dataAddress[rn] & mask;
            low = lowRaw & mask;
            high = highRaw & mask;
        }

        var zero = value == low || value == high;
        var outOfBounds = low <= high
            ? (value < low || value > high)
            : (value > high && value < low);

        // X unaffected; Z=1 if equal to either bound; C=1 if out of bounds; V/N cleared (undefined on 68020).
        _sr = (ushort)(_sr & ~(NegativeFlag | ZeroFlag | OverflowFlag | CarryFlag));
        if (zero) _sr |= ZeroFlag;
        if (outOfBounds) _sr |= CarryFlag;

        if (isChk2 && outOfBounds)
        {
            RaiseException(6);
            cycles = 40 + EffectiveAddressCycles(mode, reg, size);
        }
        else
        {
            cycles = (isChk2 ? 16 : 14) + EffectiveAddressCycles(mode, reg, size);
        }
        return true;
    }

    private bool ExecuteCas(ushort opcode, out int cycles)
    {
        var sizeCode = (opcode >> 9) & 3;
        var size = sizeCode == 1 ? 1 : sizeCode == 2 ? 2 : 4;
        var mode = (opcode >> 3) & 7;
        var reg = opcode & 7;
        // Memory alterable addressing modes only
        if (!(mode is >= 2 and <= 6 || (mode == 7 && reg is 0 or 1)))
        {
            cycles = 0;
            return false;
        }

        var ext = FetchExtensionWord();
        var du = (ext >> 6) & 7;
        var dc = ext & 7;
        var exceptionCyclesAtEntry = _exceptionCycles;
        var mem = ReadEaOnce(mode, reg, size, out var address);
        if (_exceptionCycles != exceptionCyclesAtEntry)
        {
            cycles = 12 + EffectiveAddressCycles(mode, reg, size);
            return true;
        }

        var mask = Mask(size);
        var compare = _dataAddress[dc] & mask;
        Subtract(mem & mask, compare, 0, size, affectExtend: false);
        if ((mem & mask) == compare)
        {
            WriteEaOnce(mode, reg, size, _dataAddress[du] & mask, address);
        }
        else
        {
            _dataAddress[dc] = Merge(_dataAddress[dc], mem, size);
        }
        cycles = 16 + EffectiveAddressCycles(mode, reg, size);
        return true;
    }

    private bool ExecutePackUnpk(ushort opcode, bool isPack, out int cycles)
    {
        var regX = (opcode >> 9) & 7;
        var regY = opcode & 7;
        var memMode = (opcode & 0x0008) != 0;
        var adj = FetchExtensionWord();
        var exceptionCyclesAtEntry = _exceptionCycles;

        if (isPack)
        {
            ushort src;
            if (!memMode)
            {
                src = (ushort)_dataAddress[regY];
                var sum = (ushort)(src + adj);
                var packed = (byte)(((sum >> 4) & 0xF0) | (sum & 0x0F));
                _dataAddress[regX] = (_dataAddress[regX] & 0xFFFF_FF00u) | packed;
                cycles = 6;
            }
            else
            {
                var addrY = unchecked(_dataAddress[8 + regY] - 1u);
                var lo = ReadByte(addrY);
                addrY = unchecked(addrY - 1u);
                var hi = ReadByte(addrY);
                if (_exceptionCycles != exceptionCyclesAtEntry) { cycles = 13; return true; }
                _dataAddress[8 + regY] = addrY;
                src = (ushort)((hi << 8) | lo);
                var sum = (ushort)(src + adj);
                var packed = (byte)(((sum >> 4) & 0xF0) | (sum & 0x0F));
                var stepX = regX == 7 ? 2u : 1u;
                var addrX = unchecked(_dataAddress[8 + regX] - stepX);
                WriteByte(addrX, packed);
                if (_exceptionCycles != exceptionCyclesAtEntry) { cycles = 13; return true; }
                _dataAddress[8 + regX] = addrX;
                cycles = 13;
            }
        }
        else
        {
            byte src;
            if (!memMode)
            {
                src = (byte)_dataAddress[regY];
                var unpacked = (ushort)((((src & 0xF0) << 4) | (src & 0x0F)) + adj);
                _dataAddress[regX] = (_dataAddress[regX] & 0xFFFF_0000u) | unpacked;
                cycles = 8;
            }
            else
            {
                var stepY = regY == 7 ? 2u : 1u;
                var addrY = unchecked(_dataAddress[8 + regY] - stepY);
                src = ReadByte(addrY);
                if (_exceptionCycles != exceptionCyclesAtEntry) { cycles = 13; return true; }
                _dataAddress[8 + regY] = addrY;
                var unpacked = (ushort)((((src & 0xF0) << 4) | (src & 0x0F)) + adj);
                var stepX = regX == 7 ? 2u : 1u;
                var addrX = unchecked(_dataAddress[8 + regX] - 1u);
                WriteByte(addrX, (byte)unpacked);
                addrX = unchecked(addrX - stepX);
                WriteByte(addrX, (byte)(unpacked >> 8));
                if (_exceptionCycles != exceptionCyclesAtEntry) { cycles = 13; return true; }
                _dataAddress[8 + regX] = addrX;
                cycles = 13;
            }
        }
        return true;
    }
}
