// Pochodzi z: E:\emulators\test-vibe-app-06\Emulator\Emulator.CPU6502\Cpu6502.ShiftRotate.cs
// Port z projektu właściciela; adapter do kontraktów WpfApp.Emu dodany osobno.
namespace WpfApp4.Emu.Cpu.Mos6502;

/// <summary>
/// Reprezentacja procesora MOS 6502.
/// </summary>
public partial class Cpu6502Engine
{
    private void AslAcc() => _a = ExecuteAsl(_a);

    private void LsrAcc() => _a = ExecuteLsr(_a);

    private void RolAcc() => _a = ExecuteRol(_a);

    private void RorAcc() => _a = ExecuteRor(_a);

    private byte ExecuteAsl(byte value)
    {
        bool carry = (value & 0x80) != 0;
        byte result = (byte)(value << 1);
        SetFlag(FlagC, carry);
        SetNZ(result);
        return result;
    }

    private byte ExecuteLsr(byte value)
    {
        bool carry = (value & 0x01) != 0;
        byte result = (byte)(value >> 1);
        SetFlag(FlagC, carry);
        SetNZ(result);
        return result;
    }

    private byte ExecuteRol(byte value)
    {
        bool newBit0 = (_p & FlagC) != 0;
        bool carry = (value & 0x80) != 0;
        byte result = (byte)((uint)(value << 1) | (newBit0 ? 1u : 0u));
        SetFlag(FlagC, carry);
        SetNZ(result);
        return result;
    }

    private byte ExecuteRor(byte value)
    {
        bool newBit7 = (_p & FlagC) != 0;
        bool carry = (value & 0x01) != 0;
        byte result = (byte)((uint)(value >> 1) | (newBit7 ? 0x80u : 0u));
        SetFlag(FlagC, carry);
        SetNZ(result);
        return result;
    }
}
