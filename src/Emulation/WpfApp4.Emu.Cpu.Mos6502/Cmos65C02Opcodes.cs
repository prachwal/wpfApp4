// Własna implementacja na podstawie specyfikacji WDC W65C02S.
namespace WpfApp4.Emu.Cpu.Mos6502;

public partial class Cpu6502Engine
{
    private bool ExecuteCmosOpcode(byte opcode)
    {
        int cycles;
        switch (opcode)
        {
            case 0x04: Tsb(ReadZeroPage(), 5); break;
            case 0x0C: Tsb(ReadAbsolute(), 6); break;
            case 0x14: Trb(ReadZeroPage(), 5); break;
            case 0x1C: Trb(ReadAbsolute(), 6); break;
            case 0x12: ExecuteZpIndirectAlu(opcode); break;
            case 0x32: ExecuteZpIndirectAlu(opcode); break;
            case 0x52: ExecuteZpIndirectAlu(opcode); break;
            case 0x72: ExecuteZpIndirectAlu(opcode); break;
            case 0x92: ExecuteZpIndirectAlu(opcode); break;
            case 0xB2: ExecuteZpIndirectAlu(opcode); break;
            case 0xD2: ExecuteZpIndirectAlu(opcode); break;
            case 0xF2: ExecuteZpIndirectAlu(opcode); break;
            case 0x34: BitZeroPageX(); break;
            case 0x3C: BitAbsoluteX(); break;
            case 0x64: _memory.Write(ReadZeroPage(), 0); CompleteCmosInstruction(3); break;
            case 0x74: _memory.Write(ReadZeroPageX(), 0); CompleteCmosInstruction(4); break;
            case 0x80: BranchAlways(); break;
            case 0x89: SetFlag(FlagZ, (_a & _memory.Read(_pc++)) == 0); CompleteCmosInstruction(2); break;
            case 0x9C: _memory.Write(ReadAbsolute(), 0); CompleteCmosInstruction(4); break;
            case 0x9E: _memory.Write(ReadAbsoluteX(), 0); CompleteCmosInstruction(5); break;
            case 0x1A: _a++; SetNZ(_a); CompleteCmosInstruction(2); break;
            case 0x3A: _a--; SetNZ(_a); CompleteCmosInstruction(2); break;
            case 0x5A: Push(_y); CompleteCmosInstruction(3); break;
            case 0x7A: _y = Pop(); SetNZ(_y); CompleteCmosInstruction(4); break;
            case 0xDA: Push(_x); CompleteCmosInstruction(3); break;
            case 0xFA: _x = Pop(); SetNZ(_x); CompleteCmosInstruction(4); break;
            case 0x6C: JmpIndirectCmos(); break;
            case 0x7C: JmpIndirectX(); break;
            case 0xCB: _waitingForInterrupt = true; CompleteCmosInstruction(3); break;
            case 0xDB: _halted = true; CompleteCmosInstruction(3); break;
            default:
                if ((opcode & 0x0F) == 0x07)
                {
                    ModifyZeroPageBit(opcode, set: (opcode & 0x80) != 0);
                    return true;
                }
                if ((opcode & 0x0F) == 0x0F)
                {
                    BranchZeroPageBit(opcode);
                    return true;
                }
                if (IsReservedNop(opcode, out var length, out cycles))
                {
                    for (var i = 1; i < length; i++)
                        _memory.Read(_pc++);
                    CompleteCmosInstruction(cycles);
                    return true;
                }
                return false;
        }
        return true;
    }

    private void Tsb(ushort address, int cycles)
    {
        byte value = _memory.Read(address);
        SetFlag(FlagZ, (_a & value) == 0);
        _memory.Write(address, (byte)(value | _a));
        CompleteCmosInstruction(cycles);
    }

    private void Trb(ushort address, int cycles)
    {
        byte value = _memory.Read(address);
        SetFlag(FlagZ, (_a & value) == 0);
        _memory.Write(address, (byte)(value & ~_a));
        CompleteCmosInstruction(cycles);
    }

    private void BitZeroPageX()
    {
        byte value = _memory.Read(ReadZeroPageX());
        SetFlag(FlagZ, (_a & value) == 0);
        SetFlag(FlagN, (value & 0x80) != 0);
        SetFlag(FlagV, (value & 0x40) != 0);
        CompleteCmosInstruction(4);
    }

    private void BitAbsoluteX()
    {
        byte value = _memory.Read(ReadAbsoluteX());
        SetFlag(FlagZ, (_a & value) == 0);
        SetFlag(FlagN, (value & 0x80) != 0);
        SetFlag(FlagV, (value & 0x40) != 0);
        CompleteCmosInstruction(4);
    }

    private void BranchAlways()
    {
        sbyte offset = (sbyte)_memory.Read(_pc++);
        var target = (ushort)(_pc + offset);
        CompleteCmosInstruction(3 + ((_pc & 0xFF00) != (target & 0xFF00) ? 1 : 0));
        _pc = target;
    }

    private void JmpIndirectCmos()
    {
        var pointer = ReadAbsolute();
        byte low = _memory.Read(pointer);
        byte high = _memory.Read(unchecked((ushort)(pointer + 1)));
        _pc = (ushort)(low | (high << 8));
        CompleteCmosInstruction(6);
    }

    private void JmpIndirectX()
    {
        var pointer = (ushort)(ReadAbsolute() + _x);
        byte low = _memory.Read(pointer);
        byte high = _memory.Read(unchecked((ushort)(pointer + 1)));
        _pc = (ushort)(low | (high << 8));
        CompleteCmosInstruction(6);
    }

    private void ExecuteZpIndirectAlu(byte opcode)
    {
        byte zp = (byte)_memory.Read(_pc++);
        byte low = _memory.Read(zp);
        byte high = _memory.Read((byte)(zp + 1));
        var address = (ushort)(low | (high << 8));
        byte value = _memory.Read(address);
        switch (opcode)
        {
            case 0x12: _a |= value; SetNZ(_a); break;
            case 0x32: _a &= value; SetNZ(_a); break;
            case 0x52: _a ^= value; SetNZ(_a); break;
            case 0x72: ExecuteAdc(value); break;
            case 0x92: _memory.Write(address, _a); break;
            case 0xB2: _a = value; SetNZ(_a); break;
            case 0xD2: ExecuteCmp(_a, value); break;
            case 0xF2: ExecuteSbc(value); break;
        }
        CompleteCmosInstruction(5);
    }

    private void ModifyZeroPageBit(byte opcode, bool set)
    {
        byte address = (byte)_memory.Read(_pc++);
        byte mask = (byte)(1 << ((opcode >> 4) & 0x07));
        byte value = _memory.Read(address);
        _memory.Write(address, set ? (byte)(value | mask) : (byte)(value & ~mask));
        CompleteCmosInstruction(5);
    }

    private void BranchZeroPageBit(byte opcode)
    {
        byte address = (byte)_memory.Read(_pc++);
        byte value = _memory.Read(address);
        sbyte offset = (sbyte)_memory.Read(_pc++);
        var target = (ushort)(_pc + offset);
        bool bitSet = (value & (1 << ((opcode >> 4) & 0x07))) != 0;
        bool branch = (opcode & 0x80) != 0 ? bitSet : !bitSet;
        var cycles = 5;
        if (branch)
        {
            cycles++;
            if ((_pc & 0xFF00) != (target & 0xFF00))
                cycles++;
            _pc = target;
        }
        CompleteCmosInstruction(cycles);
    }

    private ushort ReadZeroPage() => _memory.Read(_pc++);

    private ushort ReadZeroPageX() => (byte)(_memory.Read(_pc++) + _x);

    private ushort ReadAbsolute()
    {
        byte low = _memory.Read(_pc++);
        return (ushort)(low | (_memory.Read(_pc++) << 8));
    }

    private ushort ReadAbsoluteX() => (ushort)(ReadAbsolute() + _x);

    private void CompleteCmosInstruction(int cycles)
    {
        _cycle += (uint)cycles;
        _cycleCount = (byte)(cycles - 1);
        _sync = true;
    }

    private static bool IsReservedNop(byte opcode, out int length, out int cycles)
    {
        length = 1;
        cycles = 1;
        if ((opcode & 0x0F) == 0x03 || opcode is >= 0x0B and <= 0xBB && (opcode & 0x0F) == 0x0B || opcode is 0xEB or 0xFB)
            return true;
        if (opcode is 0x02 or 0x22 or 0x42 or 0x62 or 0x82 or 0xC2 or 0xE2)
        {
            length = 2;
            cycles = 2;
            return true;
        }
        if (opcode == 0x44)
        {
            length = 2;
            cycles = 3;
            return true;
        }
        if (opcode is 0x54 or 0xD4 or 0xF4)
        {
            length = 2;
            cycles = 4;
            return true;
        }
        if (opcode == 0x5C)
        {
            length = 3;
            cycles = 8;
            return true;
        }
        if (opcode is 0xDC or 0xFC)
        {
            length = 3;
            cycles = 4;
            return true;
        }
        return false;
    }
}
