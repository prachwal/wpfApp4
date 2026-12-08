namespace WpfApp4.Emu.Machines.MegaDrive;

public sealed record MegaDriveGamepadSnapshot(ushort Buttons, byte Control, bool Th, byte Phase);

/// <summary>Active-low TH-multiplexed controller port, with the extra two 6-button phases.</summary>
public sealed class MegaDriveGamepad
{
    private ushort _buttons;
    private byte _control;
    private bool _th = true;
    private byte _phase;

    public ushort Buttons { get => _buttons; set => _buttons = (ushort)(value & 0x0FFF); }
    public byte Control { get => _control; set => _control = value; }
    public bool Th => _th;
    public byte Phase => _phase;

    public MegaDriveGamepadSnapshot Capture() => new(_buttons, _control, _th, _phase);
    public void Restore(MegaDriveGamepadSnapshot snapshot)
    { _buttons = snapshot.Buttons; _control = snapshot.Control; _th = snapshot.Th; _phase = snapshot.Phase; }

    public void WriteData(byte value)
    {
        bool nextTh = (value & 0x40) != 0;
        if (nextTh != _th)
        {
            if (nextTh) _phase = (byte)Math.Min(4, _phase + 1);
            else if (_phase == 4) _phase = 0;
            _th = nextTh;
        }
    }

    public byte ReadData()
    {
        byte result = 0x3F;
        if (_phase == 3 && !_th)
        {
            if ((_buttons & (1 << 8)) != 0) result &= 0x0E; // Z, data bit 0
            if ((_buttons & (1 << 9)) != 0) result &= 0x0D; // Y, data bit 1
            return (byte)(result | (_th ? 0x40 : 0));
        }
        if (_phase == 4 && _th)
        {
            if ((_buttons & (1 << 10)) != 0) result &= 0x0E; // X
            if ((_buttons & (1 << 11)) != 0) result &= 0x0D; // Mode
            return (byte)(result | 0x40);
        }

        if ((_buttons & 1) != 0) result &= 0x3E; // Up
        if ((_buttons & 2) != 0) result &= 0x3D; // Down
        if (_th)
        {
            if ((_buttons & 4) != 0) result &= 0x3B; // Left
            if ((_buttons & 8) != 0) result &= 0x37; // Right
            if ((_buttons & 16) != 0) result &= 0x2F; // B
            if ((_buttons & 32) != 0) result &= 0x1F; // C
        }
        else
        {
            if ((_buttons & 64) != 0) result &= 0x2F; // A
            if ((_buttons & 128) != 0) result &= 0x1F; // Start
        }
        return (byte)((result & 0x3F) | (_th ? 0x40 : 0));
    }

    public byte ReadControl() => _control;
}
