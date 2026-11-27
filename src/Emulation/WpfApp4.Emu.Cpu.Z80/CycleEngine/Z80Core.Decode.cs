using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Cpu.Z80.CycleEngine;

public sealed partial class Z80Core
{
    private static readonly byte[] BaseInstructionTStates = BuildBaseInstructionTStates();
    private static readonly bool[] BaseChangesFlagsTable = BuildBaseChangesFlagsTable();
    private static readonly bool[] EdChangesFlagsTable = BuildEdChangesFlagsTable();
    private static readonly bool[] CbChangesFlagsTable = BuildCbChangesFlagsTable();

    private static byte[] BuildBaseInstructionTStates()
    {
        byte[] table = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            byte opcode = (byte)i;
            if (opcode == 0x10 || (opcode & 0xE7) == 0x20 || IsConditionalReturn(opcode) || IsConditionalCall(opcode))
            {
                table[i] = 0;
                continue;
            }

            if (opcode == 0x00)
            {
                table[i] = 4;
            }
            else if (opcode is >= 0x40 and <= 0x7F)
            {
                table[i] = (byte)(opcode == 0x76 || !IsHlRegisterTransfer(opcode) ? 4 : 7);
            }
            else if (opcode is >= 0x80 and <= 0xBF)
            {
                table[i] = (byte)((opcode & 0x07) == 0x06 ? 7 : 4);
            }
            else if (opcode == 0xC3 || IsConditionalJump(opcode))
            {
                table[i] = 10;
            }
            else if (opcode == 0xCD)
            {
                table[i] = 17;
            }
            else if (IsRestart(opcode))
            {
                table[i] = 11;
            }
            else if (opcode == 0x18)
            {
                table[i] = 12;
            }
            else if (opcode == 0xC9)
            {
                table[i] = 10;
            }
            else if (opcode is 0xE9 or 0x76 or 0xF3 or 0xFB or 0x07 or 0x0F or 0x17 or 0x1F)
            {
                table[i] = 4;
            }
            else if (IsLoadPair(opcode) || IsPop(opcode))
            {
                table[i] = 10;
            }
            else if (IsChangePair(opcode) || opcode == 0xF9)
            {
                table[i] = 6;
            }
            else if (IsAddPair(opcode) || IsPush(opcode))
            {
                table[i] = 11;
            }
            else if (opcode is 0x22 or 0x2A)
            {
                table[i] = 16;
            }
            else if (opcode == 0xE3)
            {
                table[i] = 19;
            }
            else if (IsAluImmediate(opcode))
            {
                table[i] = 7;
            }
            else if (IsIncrement(opcode))
            {
                table[i] = (byte)(((opcode >> 3) & 7) == 6 ? 11 : 4);
            }
            else if (opcode is 0xDB or 0xD3)
            {
                table[i] = 11;
            }
            else if (IsLoadImmediate(opcode))
            {
                table[i] = (byte)(opcode == 0x36 ? 10 : 7);
            }
            else
            {
                table[i] = opcode switch
                {
                    0x0A or 0x1A or 0x02 or 0x12 => 7,
                    0x3A or 0x32 => 13,
                    _ => 4,
                };
            }
        }

        return table;
    }

    private static bool[] BuildBaseChangesFlagsTable()
    {
        bool[] table = new bool[256];
        for (int i = 0; i < 256; i++)
        {
            byte opcode = (byte)i;
            table[i] = opcode is >= 0x80 and <= 0xBF or 0x27 or 0x2F or 0x37 or 0x3F
                or 0x07 or 0x0F or 0x17 or 0x1F
                || IsAluImmediate(opcode) || IsIncrement(opcode) || IsAddPair(opcode);
        }

        return table;
    }

    private static bool[] BuildEdChangesFlagsTable()
    {
        bool[] table = new bool[256];
        for (int i = 0; i < 256; i++)
        {
            table[i] = EdChangesFlags((byte)i);
        }

        return table;
    }

    private static bool[] BuildCbChangesFlagsTable()
    {
        bool[] table = new bool[256];
        for (int i = 0; i < 256; i++)
        {
            table[i] = CbChangesFlags((byte)i);
        }

        return table;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int GetInstructionTStates(byte opcode)
    {
        byte tStates = BaseInstructionTStates[opcode];
        return tStates != 0 ? tStates : GetConditionalTStates(opcode);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int GetConditionalTStates(byte opcode)
    {
        if (opcode == 0x10)
        {
            return _state.B == 1 ? 8 : 13;
        }

        if ((opcode & 0xE7) == 0x20)
        {
            return CheckCondition((opcode >> 3) & 3) ? 12 : 7;
        }

        if ((opcode & 0xC7) == 0xC0)
        {
            return CheckCondition((opcode >> 3) & 7) ? 11 : 5;
        }

        return CheckCondition((opcode >> 3) & 7) ? 17 : 10;
    }

    private void PrepareFollowingCycle()
    {
        if (PrepareControlCycle() || PrepareWordCycle())
        {
            return;
        }

        if (_opcode is >= 0x80 and <= 0xBF && (_opcode & 7) == 6)
        {
            StartRead(HlAddress(), ReadPurpose.AluOperand);
            return;
        }

        if (IsAluImmediate(_opcode))
        {
            StartRead(_state.PC, ReadPurpose.AluImmediate);
            return;
        }

        if (IsIncrement(_opcode) && ((_opcode >> 3) & 7) == 6)
        {
            StartRead(HlAddress(), ReadPurpose.IncrementHl);
            return;
        }

        if (_opcode == 0x00 || (_opcode is >= 0x40 and <= 0x7F && _opcode != 0x76 && !IsHlRegisterTransfer(_opcode)))
        {
            return;
        }

        if (_opcode is >= 0x40 and <= 0x7F && _opcode != 0x76)
        {
            if ((_opcode & 0x07) == 0x06)
            {
                _registerCode = (byte)((_opcode >> 3) & 0x07);
                StartRead(HlAddress(), ReadPurpose.RegisterFromHl);
            }
            else
            {
                _cycleWriteValue = GetRegister((byte)(_opcode & 0x07));
                StartWrite(HlAddress(), _cycleWriteValue, WritePurpose.RegisterToHl);
            }

            return;
        }

        if (IsLoadImmediate(_opcode))
        {
            _registerCode = (byte)((_opcode >> 3) & 0x07);
            StartRead(_state.PC, ReadPurpose.Immediate);
            return;
        }

        switch (_opcode)
        {
            case 0xDB:
            case 0xD3:
                StartRead(_state.PC, ReadPurpose.Immediate);
                break;
            case 0x0A:
            case 0x1A:
                _pairAddress = _opcode == 0x0A ? PairBC() : PairDE();
                StartRead(_pairAddress, ReadPurpose.AccumulatorFromPair);
                break;
            case 0x02:
            case 0x12:
                _pairAddress = _opcode == 0x02 ? PairBC() : PairDE();
                StartWrite(_pairAddress, _state.A, WritePurpose.AccumulatorToPair);
                break;
            case 0x3A:
            case 0x32:
                StartRead(_state.PC, ReadPurpose.AbsoluteLow);
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsAluImmediate(byte opcode) => (opcode & 0xC7) == 0xC6;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsIncrement(byte opcode) => (opcode & 0xC6) == 0x04;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ChangesFlags(byte opcode) =>
        _edPrefixActive
            ? EdChangesFlagsTable[_edOpcode]
            : _cbPrefixActive || _indexCbPrefixActive
            ? CbChangesFlagsTable[_cbOpcode]
            : BaseChangesFlagsTable[opcode];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsHlRegisterTransfer(byte opcode) =>
        (opcode & 0x07) == 0x06 || ((opcode >> 3) & 0x07) == 0x06;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsLoadImmediate(byte opcode) =>
        opcode is 0x06 or 0x0E or 0x16 or 0x1E or 0x26 or 0x2E or 0x36 or 0x3E;
}
