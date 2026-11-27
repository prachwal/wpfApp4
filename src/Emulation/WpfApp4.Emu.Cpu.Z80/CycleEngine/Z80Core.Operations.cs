using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Cpu.Z80.CycleEngine;

public sealed partial class Z80Core
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void CompleteInstruction()
    {
        if (_opcode is >= 0x40 and <= 0x7F && _opcode != 0x76 && !IsHlRegisterTransfer(_opcode))
        {
            byte value = GetRegister((byte)(_opcode & 0x07));
            SetRegister((byte)((_opcode >> 3) & 0x07), value);
        }

        CompleteAluInstruction();
        CompleteWordInstruction();
        CompleteControlInstruction();
        CompleteCbInstruction();
        if (_edPrefixActive)
        {
            CompleteEdInstruction();
            bool ldAiRi = _edOpcode is 0x57 or 0x5F;
            _ldAiRiCompleted = ldAiRi;
            _state.P = ldAiRi ? (byte)1 : (byte)0;
        }
        else
        {
            _ldAiRiCompleted = false;
            _state.P = 0;
        }

        _state.Q = ChangesFlags(_opcode) ? _state.F : (byte)0;
        if (_state.EI != 0)
        {
            _state.EI--;
        }

        _instructionActive = false;
        _im0InstructionActive = false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ushort HlAddress() => GetHlOrIndex();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ushort PairBC() => (ushort)((_state.B << 8) | _state.C);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ushort PairDE() => (ushort)((_state.D << 8) | _state.E);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte GetRegister(byte code, bool indexMemoryPeer = false) => code switch
    {
        0 => _state.B,
        1 => _state.C,
        2 => _state.D,
        3 => _state.E,
        4 => IndexSubstitutionActive && !indexMemoryPeer ? IndexHigh : _state.H,
        5 => IndexSubstitutionActive && !indexMemoryPeer ? IndexLow : _state.L,
        7 => _state.A,
        _ => 0,
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SetRegister(byte code, byte value, bool indexMemoryPeer = false)
    {
        switch (code)
        {
            case 0: _state.B = value; break;
            case 1: _state.C = value; break;
            case 2: _state.D = value; break;
            case 3: _state.E = value; break;
            case 4:
                if (IndexSubstitutionActive && !indexMemoryPeer) SetIndexHigh(value); else _state.H = value;
                break;
            case 5:
                if (IndexSubstitutionActive && !indexMemoryPeer) SetIndexLow(value); else _state.L = value;
                break;
            case 7: _state.A = value; break;
        }
    }
}
