namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Sirius Joyport dual-joystick adapter card (Atari 9-pin digital + Apple II analog paddles).</summary>
public sealed class Apple2JoyportCard : IApple2ExpansionCard
{
    public const int Slot = 4;

    private readonly byte[] _portState = [0xFF, 0xFF];
    private readonly byte[] _paddles = [128, 128, 128, 128];

    public string Name => "Sirius Joyport (dual joystick)";
    public bool HasSlotRom => false;
    public bool HasExpansionRom => false;

    public void SetPort(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(port));
        byte state = 0xFF;
        if (up) state &= 0xFE;
        if (down) state &= 0xFD;
        if (left) state &= 0xFB;
        if (right) state &= 0xF7;
        if (fire) state &= 0xEF;
        int index = port - 1;
        _portState[index] = state;
        int paddleBase = index * 2;
        _paddles[paddleBase] = left ? (byte)0 : right ? (byte)255 : (byte)128;
        _paddles[paddleBase + 1] = up ? (byte)0 : down ? (byte)255 : (byte)128;
    }

    public byte ReadPort(int port) => port is 1 or 2 ? _portState[port - 1] : (byte)0xFF;

    public byte ReadIo(uint offset) => (offset & 0x0F) switch
    {
        0x00 => _portState[0],
        0x01 => _portState[1],
        >= 0x04 and <= 0x07 => _paddles[(int)((offset & 0x0F) - 4)],
        _ => 0xFF,
    };

    public void WriteIo(uint offset, byte value) { }
    public byte ReadRom(uint offset) => 0xFF;
    public byte ReadExpansionRom(uint offset) => 0xFF;
    public void WriteExpansion(uint offset, byte value) { }

    public void Reset()
    {
        Array.Fill(_portState, (byte)0xFF);
        Array.Fill(_paddles, (byte)128);
    }

    public void Advance(long cycles) { }
}
