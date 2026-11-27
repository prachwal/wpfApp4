// Pochodzi z: E:\emulators\test-vibe-app-06\Emulator\Emulator.CPU6502\Cpu6502.IncDec.cs
// Port z projektu właściciela; adapter do kontraktów WpfApp.Emu dodany osobno.
namespace WpfApp4.Emu.Cpu.Mos6502;

/// <summary>
/// Reprezentacja procesora MOS 6502.
/// </summary>
public partial class Cpu6502Engine
{
    private void Inx()
    {
        _x = (byte)(_x + 1);
        SetNZ(_x);
    }

    private void Iny()
    {
        _y = (byte)(_y + 1);
        SetNZ(_y);
    }

    private void Dex()
    {
        _x = (byte)(_x - 1);
        SetNZ(_x);
    }

    private void Dey()
    {
        _y = (byte)(_y - 1);
        SetNZ(_y);
    }
}
