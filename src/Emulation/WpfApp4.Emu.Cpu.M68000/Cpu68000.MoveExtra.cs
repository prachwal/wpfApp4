using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.M68000;

public partial class Cpu68000
{
    private bool TryExecuteMoveExtra(ushort opcode, out int cycles)
    {
        if ((opcode & 0xF1C0) == 0x41C0) // LEA
        {
            var mode = (opcode >> 3) & 7;
            var register = opcode & 7;
            if (!IsControlAddressing(mode, register)) return Unhandled(out cycles);
            var destination = (opcode >> 9) & 7;
            _dataAddress[8 + destination] = DecodeEffectiveAddress(mode, register, 4, addressOnly: true);
            if (destination == 7) SyncStackPointer();
            cycles = 4 + ControlAddressCycles(mode, register);
            return true;
        }

        if ((opcode & 0xFFC0) == 0x4840) // PEA
        {
            var mode = (opcode >> 3) & 7;
            var register = opcode & 7;
            if (!IsControlAddressing(mode, register)) return Unhandled(out cycles);
            PushLong(DecodeEffectiveAddress(mode, register, 4, addressOnly: true));
            cycles = 12 + ControlAddressCycles(mode, register);
            return true;
        }

        if ((opcode & 0xFB80) == 0x4880) return ExecuteMovem(opcode, out cycles);
        if ((opcode & 0xF138) == 0x0108) return ExecuteMovep(opcode, out cycles);
        if ((opcode & 0xF1F8) is 0xC140 or 0xC148 or 0xC188)
        {
            var kind = opcode & 0xF1F8;
            var first = (opcode >> 9) & 7;
            var second = opcode & 7;
            var firstIndex = kind == 0xC148 ? first + 8 : first;
            var secondIndex = kind is 0xC148 or 0xC188 ? second + 8 : second;
            (_dataAddress[firstIndex], _dataAddress[secondIndex]) = (_dataAddress[secondIndex], _dataAddress[firstIndex]);
            if (firstIndex == 15 || secondIndex == 15) SyncStackPointer();
            cycles = 6;
            return true;
        }

        if ((opcode & 0xFFF8) is >= 0x4E50 and <= 0x4E57)
        {
            var register = opcode & 7;
            PushLong(_dataAddress[8 + register]);
            _dataAddress[8 + register] = _dataAddress[15];
            _dataAddress[15] = unchecked(_dataAddress[15] + (uint)(int)(short)FetchExtensionWord());
            SyncStackPointer();
            cycles = 16;
            return true;
        }

        if ((opcode & 0xFFF8) is >= 0x4E58 and <= 0x4E5F)
        {
            var register = opcode & 7;
            var exceptionCyclesAtEntry = _exceptionCycles;
            var stack = _dataAddress[8 + register];
            var value = ReadLong(stack);
            if (_exceptionCycles != exceptionCyclesAtEntry) { cycles = 8; return true; }
            _dataAddress[15] = unchecked(stack + 4);
            SyncStackPointer();
            _dataAddress[8 + register] = value;
            if (register == 7) SyncStackPointer();
            cycles = 12;
            return true;
        }

        if ((opcode & 0xFFC0) == 0x40C0) // MOVE SR,<ea>; unprivileged on MC68000, privileged on MC68EC020
        {
            if (Is68020 && !Supervisor)
            {
                RaiseException(8);
                cycles = 34;
                return true;
            }
            var mode = (opcode >> 3) & 7;
            var register = opcode & 7;
            if (!IsDataAlterable(mode, register)) return Unhandled(out cycles);
            var exceptionCyclesAtEntry = _exceptionCycles;
            WriteEffectiveAddress(mode, register, 2, _sr);
            var effectiveAddressCycles = EffectiveAddressCycles(mode, register, 2);
            cycles = (_exceptionCycles != exceptionCyclesAtEntry ? 4 : mode == 0 ? 6 : 8) + effectiveAddressCycles;
            return true;
        }

        if (Is68020 && (opcode & 0xFFC0) == 0x42C0) // MOVE CCR,<ea>; unprivileged on MC68EC020
        {
            var mode = (opcode >> 3) & 7;
            var register = opcode & 7;
            if (!IsDataAlterable(mode, register)) return Unhandled(out cycles);
            var exceptionCyclesAtEntry = _exceptionCycles;
            WriteEffectiveAddress(mode, register, 2, (ushort)(_sr & 0x1F));
            var effectiveAddressCycles = EffectiveAddressCycles(mode, register, 2);
            cycles = (_exceptionCycles != exceptionCyclesAtEntry ? 4 : mode == 0 ? 6 : 8) + effectiveAddressCycles;
            return true;
        }

        if ((opcode & 0xFFC0) is 0x44C0 or 0x46C0) // MOVE <ea>,CCR/SR
        {
            var mode = (opcode >> 3) & 7;
            var register = opcode & 7;
            if (!IsDataSource(mode, register)) return Unhandled(out cycles);
            if ((opcode & 0xFFC0) == 0x46C0 && !Supervisor)
            {
                RaiseException(8);
                cycles = 34;
                return true;
            }
            var exceptionCyclesAtEntry = _exceptionCycles;
            var value = (ushort)ReadEffectiveAddress(mode, register, 2);
            if (_exceptionCycles != exceptionCyclesAtEntry)
            {
                cycles = 4 + EffectiveAddressCycles(mode, register, 2);
                return true;
            }
            if ((opcode & 0xFFC0) == 0x44C0) _sr = (ushort)((_sr & 0xFFE0) | (value & 0x1F));
            else SetStatusRegister(value);
            cycles = 12 + EffectiveAddressCycles(mode, register, 2);
            return true;
        }

        if ((opcode & 0xFFF0) == 0x4E60)
        {
            if (!Supervisor)
            {
                RaiseException(8);
                cycles = 34;
                return true;
            }
            var register = opcode & 7;
            if ((opcode & 0x0008) != 0)
            {
                _dataAddress[8 + register] = _usp;
                if (register == 7) SyncStackPointer();
            }
            else _usp = _dataAddress[8 + register];
            cycles = 4;
            return true;
        }

        return Unhandled(out cycles);
    }

    private bool ExecuteMovem(ushort opcode, out int cycles)
    {
        var memoryToRegisters = (opcode & 0x0400) != 0;
        var size = (opcode & 0x0040) == 0 ? 2 : 4;
        var mode = (opcode >> 3) & 7;
        var eaRegister = opcode & 7;
        if (memoryToRegisters ? mode is not (2 or 3 or 5 or 6 or 7) || mode == 7 && eaRegister > 3
            : mode is not (2 or 4 or 5 or 6 or 7) || mode == 7 && eaRegister > 1)
            return Unhandled(out cycles);

        var mask = FetchExtensionWord();
        var address = mode is 3 or 4
            ? _dataAddress[8 + eaRegister]
            : DecodeEffectiveAddress(mode, eaRegister, size, addressOnly: true);
        var count = 0;
        var exceptionCycles = _exceptionCycles;
        var partialCycles = 12 + MovemAddressCycles(mode, eaRegister);
        if (memoryToRegisters)
        {
            for (var bit = 0; bit < 16; bit++)
            {
                if ((mask & (1 << bit)) == 0) continue;
                var index = bit;
                M68kFunctionCode? functionCode = mode == 7 && eaRegister is 2 or 3 ? CurrentProgramFunctionCode : null;
                var value = size == 2 ? (uint)(int)(short)ReadWord(address, functionCode) : ReadLong(address, functionCode);
                if (_exceptionCycles != exceptionCycles) { cycles = partialCycles; return true; }
                _dataAddress[index] = value;
                if (index == 15) SyncStackPointer();
                address = unchecked(address + (uint)size);
                count++;
            }
            if (mode == 3) { _dataAddress[8 + eaRegister] = address; if (eaRegister == 7) SyncStackPointer(); }
        }
        else if (mode == 4)
        {
            // Predecrement encodings reverse the register mask: bit 0 selects A7, bit 15 selects D0.
            Span<uint> registerValues = stackalloc uint[16];
            _dataAddress.AsSpan().CopyTo(registerValues);
            for (var bit = 0; bit < 16; bit++)
            {
                if ((mask & (1 << bit)) == 0) continue;
                var index = 15 - bit;
                var nextAddress = unchecked(address - (uint)size);
                if (size == 2) WriteWord(nextAddress, (ushort)registerValues[index]);
                else
                {
                    WriteWord(nextAddress + 2, (ushort)registerValues[index]);
                    if (_exceptionCycles == exceptionCycles) WriteWord(nextAddress, (ushort)(registerValues[index] >> 16));
                }
                if (_exceptionCycles != exceptionCycles) { cycles = partialCycles; return true; }
                address = nextAddress;
                _dataAddress[8 + eaRegister] = address;
                if (eaRegister == 7) SyncStackPointer();
                count++;
            }
        }
        else
        {
            for (var bit = 0; bit < 16; bit++)
            {
                if ((mask & (1 << bit)) == 0) continue;
                if (size == 2) WriteWord(address, (ushort)_dataAddress[bit]);
                else WriteLong(address, _dataAddress[bit]);
                if (_exceptionCycles != exceptionCycles) { cycles = partialCycles; return true; }
                address = unchecked(address + (uint)size);
                count++;
            }
        }
        cycles = (memoryToRegisters ? 12 : 8) + count * (size == 2 || Is68020 ? 4 : 8) + MovemAddressCycles(mode, eaRegister);
        return true;
    }

    private static int MovemAddressCycles(int mode, int register) => mode switch
    {
        2 or 3 or 4 => 0,
        5 => 4,
        6 => 6,
        7 when register is 0 or 2 => 4,
        7 when register is 1 => 8,
        7 => 6,
        _ => 0
    };


    private bool ExecuteMovep(ushort opcode, out int cycles)
    {
        var dataToMemory = (opcode & 0x0080) != 0;
        var size = (opcode & 0x0040) == 0 ? 2 : 4;
        var dataRegister = (opcode >> 9) & 7;
        var addressRegister = opcode & 7;
        var address = unchecked(_dataAddress[8 + addressRegister] + (uint)(int)(short)FetchExtensionWord());
        if (dataToMemory)
        {
            var value = _dataAddress[dataRegister];
            WriteByte(address, (byte)(value >> (size == 4 ? 24 : 8)));
            WriteByte(address + 2, (byte)(value >> (size == 4 ? 16 : 0)));
            if (size == 4)
            {
                WriteByte(address + 4, (byte)(value >> 8));
                WriteByte(address + 6, (byte)value);
            }
        }
        else
        {
            uint value = (uint)ReadByte(address) << (size == 4 ? 24 : 8);
            value |= (uint)ReadByte(address + 2) << (size == 4 ? 16 : 0);
            if (size == 4)
            {
                value |= (uint)ReadByte(address + 4) << 8;
                value |= ReadByte(address + 6);
            }
            _dataAddress[dataRegister] = size == 2 ? (_dataAddress[dataRegister] & 0xFFFF_0000) | (value & 0xFFFF) : value;
        }
        cycles = size == 2 ? 16 : 24;
        return true;
    }

    private static bool IsControlAddressing(int mode, int register) => mode is 2 or 5 or 6 || mode == 7 && register <= 3;
    internal int EffectiveAddressCyclesForCpu(int mode, int register, int size) =>
        EffectiveAddressCycles(mode, register, Is68020 && size == 4 ? 2 : size);
    internal static int EffectiveAddressCycles(int mode, int register, int size) => mode switch
    {
        0 or 1 => 0,
        2 or 3 => size == 4 ? 8 : 4,
        4 => size == 4 ? 10 : 6,
        5 => size == 4 ? 12 : 8,
        6 => size == 4 ? 14 : 10,
        7 when register == 0 => size == 4 ? 12 : 8,
        7 when register == 1 => size == 4 ? 16 : 12,
        7 when register == 2 => size == 4 ? 12 : 8,
        7 when register == 3 => size == 4 ? 14 : 10,
        7 when register == 4 => size == 4 ? 8 : 4,
        _ => 0
    };

    private static int ControlAddressCycles(int mode, int register) => mode switch
    {
        2 => 0,
        5 => 4,
        6 => 8,
        7 when register is 0 or 2 => 4,
        7 => 8,
        _ => 0
    };

    private static bool Unhandled(out int cycles) { cycles = 0; return false; }
}
