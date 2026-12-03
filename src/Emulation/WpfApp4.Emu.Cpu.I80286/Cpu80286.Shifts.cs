using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80286;

/// <summary>Shift/rotate and condition evaluation.</summary>
public sealed partial class Cpu80286
{
    // --- shift/rotate (GRP2) ---

    internal byte ExecuteShift8(int op, byte v, int count)
    {
        count &= 0x1F;
        if (count == 0) return v;
        bool cf = _state.CF;
        byte result = v;
        for (int i = 0; i < count; i++)
        {
            switch (op)
            {
                case 0: cf = (result & 0x80) != 0; result = (byte)((result << 1) | (cf ? 1 : 0)); break; // ROL
                case 1: cf = (result & 0x01) != 0; result = (byte)((result >> 1) | (cf ? 0x80 : 0)); break; // ROR
                case 2: { bool newCf = (result & 0x80) != 0; result = (byte)((result << 1) | (cf ? 1 : 0)); cf = newCf; break; } // RCL
                case 3: { bool newCf = (result & 0x01) != 0; result = (byte)((result >> 1) | (cf ? 0x80 : 0)); cf = newCf; break; } // RCR
                case 4: cf = (result & 0x80) != 0; result = (byte)(result << 1); break; // SHL/SAL
                case 5: cf = (result & 0x01) != 0; result = (byte)(result >> 1); break; // SHR
                case 7: cf = (result & 0x01) != 0; result = (byte)((sbyte)result >> 1); break; // SAR
                default: throw new ArgumentOutOfRangeException(nameof(op));
            }
        }

        _state.CF = cf;
        if (op is 4 or 5 or 7) // shifts touch SF/ZF/PF; rotates don't
        {
            _state.SF = (result & 0x80) != 0;
            _state.ZF = result == 0;
            _state.PF = EvenParity(result);
        }

        if (count == 1)
        {
            bool resultMsb = (result & 0x80) != 0;
            _state.OF = op switch
            {
                // ROL/RCL/SHL: OF = MSB(result) XOR CF(after) — the two bits shifted through the top.
                // ROR/RCR: OF = MSB(result) XOR bit6(result) — MSB is the bit rotated in, bit6 the
                // bit that would be lost next — NOT CF(after). Verified against the SingleStepTests
                // hardware suite (see the E24 implementation report).
                0 or 2 or 4 => resultMsb ^ cf,
                1 or 3 => resultMsb ^ ((result & 0x40) != 0),
                5 => (v & 0x80) != 0, // SHR
                7 => false, // SAR
                _ => _state.OF,
            };
        }

        return result;
    }

    internal ushort ExecuteShift16(int op, ushort v, int count)
    {
        count &= 0x1F;
        if (count == 0) return v;
        bool cf = _state.CF;
        ushort result = v;
        for (int i = 0; i < count; i++)
        {
            switch (op)
            {
                case 0: cf = (result & 0x8000) != 0; result = (ushort)((result << 1) | (cf ? 1 : 0)); break;
                case 1: cf = (result & 0x0001) != 0; result = (ushort)((result >> 1) | (cf ? 0x8000 : 0)); break;
                case 2: { bool newCf = (result & 0x8000) != 0; result = (ushort)((result << 1) | (cf ? 1 : 0)); cf = newCf; break; }
                case 3: { bool newCf = (result & 0x0001) != 0; result = (ushort)((result >> 1) | (cf ? 0x8000 : 0)); cf = newCf; break; }
                case 4: cf = (result & 0x8000) != 0; result = (ushort)(result << 1); break;
                case 5: cf = (result & 0x0001) != 0; result = (ushort)(result >> 1); break;
                case 7: cf = (result & 0x0001) != 0; result = (ushort)((short)result >> 1); break;
                default: throw new ArgumentOutOfRangeException(nameof(op));
            }
        }

        _state.CF = cf;
        if (op is 4 or 5 or 7)
        {
            _state.SF = (result & 0x8000) != 0;
            _state.ZF = result == 0;
            _state.PF = EvenParity((byte)result);
        }

        if (count == 1)
        {
            bool resultMsb = (result & 0x8000) != 0;
            _state.OF = op switch
            {
                0 or 2 or 4 => resultMsb ^ cf,
                1 or 3 => resultMsb ^ ((result & 0x4000) != 0),
                5 => (v & 0x8000) != 0,
                7 => false,
                _ => _state.OF,
            };
        }

        return result;
    }

    /// <summary>The 16 80286 jump conditions, cc = low nibble of the Jcc opcode (0x70-0x7F, and the
    /// undocumented 0x60-0x6F alias — see docs/emulation/archive/tasks/E24-cpu-80286.md).</summary>
    private bool EvalCond(int cc) => cc switch
    {
        0 => _state.OF, // JO
        1 => !_state.OF, // JNO
        2 => _state.CF, // JB/JC
        3 => !_state.CF, // JNB/JNC
        4 => _state.ZF, // JZ/JE
        5 => !_state.ZF, // JNZ/JNE
        6 => _state.CF || _state.ZF, // JBE/JNA
        7 => !_state.CF && !_state.ZF, // JA/JNBE
        8 => _state.SF, // JS
        9 => !_state.SF, // JNS
        10 => _state.PF, // JP/JPE
        11 => !_state.PF, // JNP/JPO
        12 => _state.SF != _state.OF, // JL/JNGE
        13 => _state.SF == _state.OF, // JGE/JNL
        14 => _state.ZF || _state.SF != _state.OF, // JLE/JNG
        15 => !_state.ZF && _state.SF == _state.OF, // JG/JNLE
        _ => throw new ArgumentOutOfRangeException(nameof(cc)),
    };
}
