namespace WpfApp4.Emu.Machines.Amiga;

public enum AmigaParallelDevice
{
    None = 0,
    FourPlayerAdapter = 1
}

/// <summary>
/// Classic Amiga parallel port (CIA-A PRB data lines + CIA-B PRA BUSY/POUT/SEL) supporting the
/// standard 4-player joystick adapter (Classical/Protovision/Individual Computers wiring):
/// Player 3 directions on PRB bits 0..3 (up, down, left, right, active-low), Fire on CIA-B PRA bit 2 (/SEL).
/// Player 4 directions on PRB bits 4..7 (up, down, left, right, active-low), Fire on CIA-B PRA bit 1 (/POUT).
/// </summary>
public sealed class AmigaParallelPort
{
    private AmigaParallelDevice _device;
    private byte _dataLines = 0xFF;
    private byte _statusLines = 0xFF; // bit 0=BUSY, bit 1=POUT, bit 2=SEL (active-low fire pins)

    public AmigaParallelDevice Device
    {
        get => _device;
        set
        {
            _device = value;
            if (value == AmigaParallelDevice.None) { _dataLines = 0xFF; _statusLines = 0xFF; }
        }
    }

    public byte DataLines => _device == AmigaParallelDevice.None ? (byte)0xFF : _dataLines;
    public byte StatusLines => _device == AmigaParallelDevice.None ? (byte)0xFF : _statusLines;

    public void SetFourPlayerJoystick(int player, bool up, bool down, bool left, bool right, bool fire)
    {
        if (player is not (3 or 4)) throw new ArgumentOutOfRangeException(nameof(player), "4-player adapter supports players 3 and 4.");
        if (_device != AmigaParallelDevice.FourPlayerAdapter) return;

        int shift = player == 3 ? 0 : 4;
        byte mask = (byte)(0x0F << shift);
        byte dirs = 0x0F;
        if (up) dirs &= 0xFE;
        if (down) dirs &= 0xFD;
        if (left) dirs &= 0xFB;
        if (right) dirs &= 0xF7;
        _dataLines = (byte)((_dataLines & ~mask) | (dirs << shift));

        byte fireBit = (byte)(player == 3 ? 0x04 : 0x02); // bit 2 = /SEL (P3), bit 1 = /POUT (P4)
        if (fire) _statusLines &= (byte)~fireBit;
        else _statusLines |= fireBit;
    }

    public void Reset()
    {
        _dataLines = 0xFF;
        _statusLines = 0xFF;
    }
}
