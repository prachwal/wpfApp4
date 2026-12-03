using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80286;

/// <summary>Flag computation and the ALU/INC/DEC/NEG/NOT primitives.</summary>
public sealed partial class Cpu80286
{
    // --- flags — see docs/emulation/archive/tasks/E24-cpu-80286.md for the implementation notes and source links ---

    private void SetAddFlags(int a, int b, int carryIn, int rawResult, bool word)
    {
        int mask = word ? 0xFFFF : 0xFF;
        int signBit = word ? 0x8000 : 0x80;
        int result = rawResult & mask;
        _state.CF = rawResult > mask;
        _state.AF = ((a & 0xF) + (b & 0xF) + carryIn) > 0xF;
        bool signA = (a & signBit) != 0, signB = (b & signBit) != 0, signR = (result & signBit) != 0;
        _state.OF = signA == signB && signR != signA;
        _state.PF = EvenParity((byte)result);
        _state.ZF = result == 0;
        _state.SF = signR;
    }

    private void SetSubFlags(int a, int b, int borrowIn, int rawResult, bool word)
    {
        int mask = word ? 0xFFFF : 0xFF;
        int signBit = word ? 0x8000 : 0x80;
        int result = rawResult & mask;
        _state.CF = rawResult < 0;
        _state.AF = ((a & 0xF) - (b & 0xF) - borrowIn) < 0;
        bool signA = (a & signBit) != 0, signB = (b & signBit) != 0, signR = (result & signBit) != 0;
        _state.OF = signA != signB && signR != signA;
        _state.PF = EvenParity((byte)result);
        _state.ZF = result == 0;
        _state.SF = signR;
    }

    /// <summary>AND/OR/XOR/TEST: CF=OF=0 always, AF left at a deterministic false (the ISA spec
    /// calls it undefined — false is a documented, reproducible choice rather than stale state).</summary>
    private void SetLogicFlags(int result, bool word)
    {
        int mask = word ? 0xFFFF : 0xFF;
        int signBit = word ? 0x8000 : 0x80;
        _state.CF = false;
        _state.OF = false;
        _state.AF = false;
        _state.PF = EvenParity((byte)result);
        _state.ZF = (result & mask) == 0;
        _state.SF = (result & signBit) != 0;
    }

    /// <summary>INC/DEC: like Add/SubFlags' AF/OF/PF/ZF/SF, but CF is untouched — the one
    /// documented asymmetry from the rest of the ALU family (same shape as this repo's other
    /// CPUs' SetIncDecFlags helpers).</summary>
    private void SetIncDecFlags(int a, int b, int rawResult, bool word, bool subtract)
    {
        int mask = word ? 0xFFFF : 0xFF;
        int signBit = word ? 0x8000 : 0x80;
        int result = rawResult & mask;
        _state.AF = subtract ? ((a & 0xF) - (b & 0xF)) < 0 : ((a & 0xF) + (b & 0xF)) > 0xF;
        bool signA = (a & signBit) != 0, signB = (b & signBit) != 0, signR = (result & signBit) != 0;
        _state.OF = subtract ? (signA != signB && signR != signA) : (signA == signB && signR != signA);
        _state.PF = EvenParity((byte)result);
        _state.ZF = result == 0;
        _state.SF = signR;
    }

    // --- ALU op family (ADD/OR/ADC/SBB/AND/SUB/XOR/CMP — the GRP1 order, reused by the base
    // 0x00-0x3D opcode-space family since both share the same 3-bit op field) ---

    private byte ComputeAlu8(int aluOp, byte dest, byte src)
    {
        int carryIn = _state.CF ? 1 : 0;
        int result;
        switch (aluOp)
        {
            case 0: result = dest + src; SetAddFlags(dest, src, 0, result, false); break; // ADD
            case 1: result = dest | src; SetLogicFlags(result, false); break; // OR
            case 2: result = dest + src + carryIn; SetAddFlags(dest, src, carryIn, result, false); break; // ADC
            case 3: result = dest - src - carryIn; SetSubFlags(dest, src, carryIn, result, false); break; // SBB
            case 4: result = dest & src; SetLogicFlags(result, false); break; // AND
            case 5: result = dest - src; SetSubFlags(dest, src, 0, result, false); break; // SUB
            case 6: result = dest ^ src; SetLogicFlags(result, false); break; // XOR
            case 7: result = dest - src; SetSubFlags(dest, src, 0, result, false); break; // CMP — caller discards
            default: throw new ArgumentOutOfRangeException(nameof(aluOp));
        }

        return (byte)result;
    }

    private ushort ComputeAlu16(int aluOp, ushort dest, ushort src)
    {
        int carryIn = _state.CF ? 1 : 0;
        int result;
        switch (aluOp)
        {
            case 0: result = dest + src; SetAddFlags(dest, src, 0, result, true); break;
            case 1: result = dest | src; SetLogicFlags(result, true); break;
            case 2: result = dest + src + carryIn; SetAddFlags(dest, src, carryIn, result, true); break;
            case 3: result = dest - src - carryIn; SetSubFlags(dest, src, carryIn, result, true); break;
            case 4: result = dest & src; SetLogicFlags(result, true); break;
            case 5: result = dest - src; SetSubFlags(dest, src, 0, result, true); break;
            case 6: result = dest ^ src; SetLogicFlags(result, true); break;
            case 7: result = dest - src; SetSubFlags(dest, src, 0, result, true); break;
            default: throw new ArgumentOutOfRangeException(nameof(aluOp));
        }

        return (ushort)result;
    }

    private byte Inc8(byte v) { int r = v + 1; SetIncDecFlags(v, 1, r, false, false); return (byte)r; }
    private byte Dec8(byte v) { int r = v - 1; SetIncDecFlags(v, 1, r, false, true); return (byte)r; }
    private ushort Inc16(ushort v) { int r = v + 1; SetIncDecFlags(v, 1, r, true, false); return (ushort)r; }
    private ushort Dec16(ushort v) { int r = v - 1; SetIncDecFlags(v, 1, r, true, true); return (ushort)r; }

    private byte Neg8(byte v) { int r = 0 - v; SetSubFlags(0, v, 0, r, false); return (byte)r; }
    private ushort Neg16(ushort v) { int r = 0 - v; SetSubFlags(0, v, 0, r, true); return (ushort)r; }
    private static byte Not8(byte v) => (byte)~v;
    private static ushort Not16(ushort v) => (ushort)~v;
}
