using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.M68000;

public sealed partial class Cpu68000
{
    private bool TryExecuteControlExtra(ushort opcode, out int cycles)
    {
        if ((opcode & 0xFFF8) == 0x4840) // SWAP Dn
        {
            var register = opcode & 7;
            var value = _dataAddress[register];
            value = (value << 16) | (value >> 16);
            _dataAddress[register] = value;
            SetLogicFlags(value, 4);
            cycles = 4;
            return true;
        }

        if ((opcode & 0xFFF8) == 0x4880) // EXT.W Dn
        {
            var register = opcode & 7;
            var value = (uint)(int)(sbyte)_dataAddress[register];
            _dataAddress[register] = (_dataAddress[register] & 0xFFFF_0000) | (value & 0xFFFF);
            SetLogicFlags(value, 2);
            cycles = 4;
            return true;
        }

        if ((opcode & 0xFFF8) == 0x48C0) // EXT.L Dn
        {
            var register = opcode & 7;
            var value = (uint)(int)(short)_dataAddress[register];
            _dataAddress[register] = value;
            SetLogicFlags(value, 4);
            cycles = 4;
            return true;
        }

        if ((opcode & 0xF0F8) == 0x50C8) // DBcc
        {
            var condition = (opcode >> 8) & 15;
            var register = opcode & 7;
            var displacement = (short)FetchExtensionWord();
            if (TestCondition(condition))
            {
                cycles = 12;
                return true;
            }

            var oldRegister = _dataAddress[register];
            var counter = (ushort)(oldRegister - 1);
            if (counter != 0xFFFF)
            {
                var exceptionCyclesAtEntry = _exceptionCycles;
                SetPcAndPrefetch(unchecked((uint)((int)_pc - 2 + displacement)));
                if (_exceptionCycles != exceptionCyclesAtEntry)
                {
                    cycles = 10;
                    return true;
                }
                _dataAddress[register] = (oldRegister & 0xFFFF_0000) | counter;
                cycles = 10;
            }
            else
            {
                _dataAddress[register] = (oldRegister & 0xFFFF_0000) | counter;
                cycles = 14;
            }
            return true;
        }

        if ((opcode & 0xF0C0) == 0x50C0) // Scc
        {
            var mode = (opcode >> 3) & 7;
            var register = opcode & 7;
            if (!IsDataAlterable(mode, register)) return Unhandled(out cycles);
            var conditionMet = TestCondition((opcode >> 8) & 15);
            var value = conditionMet ? 0xFFu : 0u;
            WriteEffectiveAddress(mode, register, 1, value);
            cycles = mode == 0 ? conditionMet ? 6 : 4 : mode switch
            {
                2 or 3 => 12,
                4 => 14,
                5 => 16,
                6 => 18,
                7 when register == 0 => 16,
                7 when register == 1 => 20,
                _ => 8
            };
            return true;
        }

        if ((opcode & 0xFFF0) == 0x4E40) // TRAP #n
        {
            RaiseException(32 + (opcode & 15));
            cycles = 34;
            return true;
        }

        if (opcode == 0x4E76) // TRAPV
        {
            if ((_sr & OverflowFlag) != 0)
            {
                RaiseException(7);
                cycles = 34;
            }
            else cycles = 4;
            return true;
        }

        if (opcode == 0x4AFC) // ILLEGAL
        {
            RaiseException(4);
            cycles = 34;
            return true;
        }

        if ((opcode & 0xF1C0) == 0x4180) // CHK <ea>,Dn
        {
            var mode = (opcode >> 3) & 7;
            var register = opcode & 7;
            if (!IsDataSource(mode, register)) return Unhandled(out cycles);
            var exceptionCyclesAtEntry = _exceptionCycles;
            var bound = (short)ReadEffectiveAddress(mode, register, 2);
            if (_exceptionCycles != exceptionCyclesAtEntry)
            {
                cycles = 4 + EffectiveAddressCycles(mode, register, 2);
                return true;
            }

            var data = (short)_dataAddress[(opcode >> 9) & 7];
            _sr = (ushort)(_sr & ~(NegativeFlag | ZeroFlag | OverflowFlag | CarryFlag));
            if (data < 0)
            {
                SetFlag(NegativeFlag, true);
                RaiseException(6);
                cycles = (unchecked((ushort)(bound - data)) > short.MaxValue ? 38 : 40) + EffectiveAddressCycles(mode, register, 2);
            }
            else if (data > bound)
            {
                RaiseException(6);
                cycles = 38 + EffectiveAddressCycles(mode, register, 2);
            }
            else cycles = 10 + EffectiveAddressCycles(mode, register, 2);
            return true;
        }

        if (opcode == 0x4E70) // RESET
        {
            if (!Supervisor)
            {
                RaiseException(8);
                cycles = 34;
            }
            else
            {
                _m68kBus?.OnResetInstruction();
                cycles = 132;
            }
            return true;
        }

        if (opcode == 0x4E72) // STOP #<sr>
        {
            cycles = ExecuteStop(opcode);
            return true;
        }

        if (opcode == 0x4E73) // RTE
        {
            if (!Supervisor)
            {
                RaiseException(8);
                cycles = 34;
            }
            else if (Is68020)
            {
                cycles = ExecuteRte68020();
            }
            else
            {
                var stack = _dataAddress[15];
                var status = ReadWord(stack, M68kFunctionCode.SupervisorData);
                var pc = ReadLong(stack + 2, M68kFunctionCode.SupervisorData);
                _dataAddress[15] = unchecked(stack + 6);
                SyncStackPointer();
                SetStatusRegister(status);
                SetPcAndPrefetch(pc);
                cycles = 20;
            }
            return true;
        }

        if (opcode == 0x4E77) // RTR
        {
            var stack = _dataAddress[15];
            var ccr = ReadWord(stack, CurrentDataFunctionCode);
            var pc = ReadLong(stack + 2, CurrentDataFunctionCode);
            _dataAddress[15] = unchecked(stack + 6);
            SyncStackPointer();
            _sr = (ushort)((_sr & 0xFFE0) | (ccr & 0x1F));
            SetPcAndPrefetch(pc);
            cycles = 20;
            return true;
        }

        cycles = 0;
        return false;
    }

    private int ExecuteStop(ushort opcode)
    {
        if (!Supervisor)
        {
            RaiseException(8);
            return 34;
        }
        SetStatusRegister(_instructionIrc);
        _pc = (_instructionPc + 4) & 0x00FF_FFFF;
        _ird = opcode;
        _irc = _instructionIrc;
        _prefetchValid = false;
        _halted = true;
        return 4;
    }
}
