namespace WpfApp4.Emu.Cpu.M68000;

public partial class Cpu68000
{
    private bool TryExecuteMoveControl(ushort opcode, out int cycles)
    {
        if ((opcode & 0xF100) == 0x7000)
        {
            var register = (opcode >> 9) & 7;
            var value = (uint)(int)(sbyte)opcode;
            _dataAddress[register] = value;
            SetLogicFlags(value, 4);
            cycles = 4;
            return true;
        }

        var top = opcode >> 12;
        if (top is 1 or 2 or 3)
        {
            var size = top == 1 ? 1 : top == 3 ? 2 : 4;
            var sourceMode = (opcode >> 3) & 7; var sourceRegister = opcode & 7;
            var destinationMode = (opcode >> 6) & 7; var destinationRegister = (opcode >> 9) & 7;
            var exceptionCyclesAtEntry = _exceptionCycles;
            var value = ReadEffectiveAddress(sourceMode, sourceRegister, size);
            if (_exceptionCycles != exceptionCyclesAtEntry)
            {
                cycles = 4 + EffectiveAddressCycles(sourceMode, sourceRegister, size) - (size == 4 ? 4 : 0);
                return true;
            }
            if (destinationMode == 1)
            {
                if (size == 1) { cycles = 0; return false; }
                _dataAddress[8 + destinationRegister] = size == 2 ? (uint)(int)(short)value : value;
                if (destinationRegister == 7) SyncStackPointer();
                cycles = 4 + EffectiveAddressCyclesForCpu(sourceMode, sourceRegister, size);
                return true;
            }
            var partialLongFlags = false;
            if (size == 4)
            {
                var directSource = sourceMode < 2 || sourceMode == 7 && sourceRegister == 4;
                if (directSource && destinationMode is 2 or 3)
                {
                    partialLongFlags = true;
                }
                else if (directSource && destinationMode is 5 or 6)
                {
                    partialLongFlags = true;
                    // This odd-write path follows the high-word phase in MAME's generated 68000 microcode (m68000-sdf.cpp).
                    SetFlag(NegativeFlag, (value & 0x8000_0000) != 0);
                    if ((value & 0xFFFF_0000) != 0) SetFlag(ZeroFlag, false);
                }
                else if (!directSource && (destinationMode is 2 or 3 || destinationMode == 7 && destinationRegister == 1))
                {
                    partialLongFlags = true;
                    SetLogicFlags(value, 2);
                }
                else SetLogicFlags(value, size);
            }
            else SetLogicFlags(value, size);
            _moveDestinationWrite = true;
            WriteEffectiveAddress(destinationMode, destinationRegister, size, value);
            _moveDestinationWrite = false;
            if (_exceptionCycles != exceptionCyclesAtEntry)
            {
                cycles = 4 + EffectiveAddressCycles(sourceMode, sourceRegister, size)
                    + EffectiveAddressCycles(destinationMode, destinationRegister, size)
                    - (size == 2 && sourceMode >= 2 && destinationMode == 7 && destinationRegister == 1 ? 4 : 0)
                    - (size == 4 && sourceMode >= 2 && destinationMode == 7 && destinationRegister == 1 ? 4 : 0)
                    - (size == 4 ? 4 : 0) + (destinationMode == 4 ? 2 : 0);
                return true;
            }
            if (partialLongFlags) SetLogicFlags(value, size);
            var destinationCycles = EffectiveAddressCyclesForCpu(destinationMode, destinationRegister, size);
            if (destinationMode == 4) destinationCycles -= 2;
            cycles = 4 + EffectiveAddressCyclesForCpu(sourceMode, sourceRegister, size)
                + destinationCycles;
            return true;
        }

        if ((opcode & 0xF000) == 0x6000)
        {
            var condition = (opcode >> 8) & 15;
            var displacement = (int)(sbyte)opcode;
            var branchBase = _pc;
            if ((byte)opcode == 0) displacement = (short)FetchExtensionWord();
            else if (Is68020 && (byte)opcode == 0xFF) displacement = (int)FetchExtensionLong();
            if (condition == 1)
            {
                PushLong(_pc);
                SetPcAndPrefetch((uint)((int)branchBase + displacement));
                cycles = 18;
                return true;
            }
            if (condition == 0 || TestCondition(condition))
            {
                SetPcAndPrefetch((uint)((int)branchBase + displacement));
                cycles = 10;
            }
            else cycles = (byte)opcode == 0 ? 12 : 8;
            return true;
        }

        if ((opcode & 0xFFC0) == 0x4E80 || (opcode & 0xFFC0) == 0x4EC0)
        {
            var mode = (opcode >> 3) & 7; var register = opcode & 7;
            if (!IsControlAddressing(mode, register)) { cycles = 0; return false; }
            var target = DecodeEffectiveAddress(mode, register, 4, addressOnly: true);
            var subroutine = (opcode & 0x0040) == 0;
            var returnPc = _pc;
            cycles = ControlFlowCycles(mode, register, subroutine);
            var exceptionCyclesAtEntry = _exceptionCycles;
            SetPcAndPrefetch(target);
            if (_exceptionCycles != exceptionCyclesAtEntry)
            {
                if (subroutine) cycles = ControlFlowCycles(mode, register, false);
                return true;
            }
            if (subroutine) PushLong(returnPc);
            return true;
        }

        if (opcode == 0x4E75)
        {
            SetPcAndPrefetch(PopLong()); cycles = 16; return true;
        }

        cycles = 0;
        return false;
    }

    internal bool TestCondition(int condition)
    {
        var c = (_sr & CarryFlag) != 0; var v = (_sr & OverflowFlag) != 0;
        var z = (_sr & ZeroFlag) != 0; var n = (_sr & NegativeFlag) != 0;
        return condition switch
        {
            0 => true, 1 => false, 2 => !c && !z, 3 => c || z, 4 => !c, 5 => c, 6 => !z, 7 => z,
            8 => !v, 9 => v, 10 => !n, 11 => n, 12 => n == v, 13 => n != v, 14 => !z && n == v, 15 => z || n != v,
            _ => false
        };
    }

    private static int ControlFlowCycles(int mode, int register, bool subroutine) => (mode, register, subroutine) switch
    {
        (2, _, false) => 8,
        (2, _, true) => 16,
        (5, _, false) or (7, 0 or 2, false) => 10,
        (5, _, true) or (7, 0 or 2, true) => 18,
        (6, _, false) or (7, 3, false) => 14,
        (6, _, true) or (7, 3, true) => 22,
        (7, 1, false) => 12,
        (7, 1, true) => 20,
        _ => 0
    };

    internal void SetPcAndPrefetch(uint address)
    {
        _pc = address;
        var exceptionCycles = _exceptionCycles;
        var instruction = ReadProgramWord(_pc);
        if (_exceptionCycles != exceptionCycles) return;
        _pc &= _addressMask;
        _ird = instruction;
        _irdHitCache = _lastProgramFetchHitCache;
        var prefetched = ReadProgramWord((_pc + 2) & _addressMask);
        if (_exceptionCycles != exceptionCycles) return;
        _irc = prefetched;
        _ircHitCache = _lastProgramFetchHitCache;
        _prefetchValid = true;
    }

    private void RefillPrefetch()
    {
        var exceptionCycles = _exceptionCycles;
        var instruction = ReadProgramWord(_pc);
        if (_exceptionCycles != exceptionCycles) return;
        _ird = instruction;
        _irdHitCache = _lastProgramFetchHitCache;
        var prefetched = ReadProgramWord((_pc + 2) & _addressMask);
        if (_exceptionCycles != exceptionCycles) return;
        _irc = prefetched;
        _ircHitCache = _lastProgramFetchHitCache;
        _prefetchValid = true;
    }

    internal void PushLong(uint value)
    {
        _dataAddress[15] = unchecked(_dataAddress[15] - 4);
        SyncStackPointer();
        WriteLong(_dataAddress[15], value);
    }

    internal uint PopLong()
    {
        var exceptionCyclesAtEntry = _exceptionCycles;
        var value = ReadLong(_dataAddress[15]);
        if (_exceptionCycles != exceptionCyclesAtEntry) return value;
        _dataAddress[15] = unchecked(_dataAddress[15] + 4);
        SyncStackPointer();
        return value;
    }
}
