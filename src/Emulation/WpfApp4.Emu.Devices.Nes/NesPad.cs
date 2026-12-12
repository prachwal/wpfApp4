namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// Standard NES controller: an 8-bit parallel-in serial-out shift register read through $4016/$4017.
/// Strobe high keeps reloading the register (reads return A); on the falling edge the state is latched and
/// the eight button bits come out in order A, B, Select, Start, Up, Down, Left, Right, then 1s.
/// Source: nesdev wiki "Standard controller" (strobe and serial report).
/// </summary>
public sealed class NesPad
{
    private bool _strobe;
    private byte _latch;
    private int _index;

    /// <summary>Pressed buttons, bit 0 = A, 1 = B, 2 = Select, 3 = Start, 4 = Up, 5 = Down, 6 = Left, 7 = Right (1 = pressed).</summary>
    public byte Buttons { get; set; }

    /// <summary>Writes bit 0 of $4016 to the pad. A falling edge latches <see cref="Buttons"/> and restarts the report.</summary>
    public void Strobe(bool level)
    {
        if (_strobe && !level)
        {
            _latch = Buttons;
            _index = 0;
        }

        _strobe = level;
    }

    /// <summary>Next serial bit (bit 0 of a $4016/$4017 read). Strobe high: always A. After eight bits: 1.</summary>
    public bool ReadBit()
    {
        if (_strobe)
        {
            return (Buttons & 1) != 0;
        }

        if (_index >= 8)
        {
            return true;
        }

        bool bit = ((_latch >> _index) & 1) != 0;
        _index++;
        return bit;
    }

    public byte[] CaptureState() => [Buttons, _latch, (byte)_index, _strobe ? (byte)1 : (byte)0];

    public void RestoreState(byte[] s)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentOutOfRangeException.ThrowIfNotEqual(s.Length, 4);

        Buttons = s[0];
        _latch = s[1];
        _index = s[2];
        _strobe = s[3] != 0;
    }
}
