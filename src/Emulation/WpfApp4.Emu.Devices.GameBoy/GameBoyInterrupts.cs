namespace WpfApp4.Emu.Devices.GameBoy;

[Flags]
public enum GameBoyInterrupt : byte
{
    None = 0,
    VBlank = 1,
    LcdStat = 2,
    Timer = 4,
    Serial = 8,
    Joypad = 16
}

public readonly record struct GameBoyInterruptState(byte Enabled, byte Requested);

public sealed class GameBoyInterruptController
{
    public byte Enabled { get; private set; }
    public byte Requested { get; private set; }
    public byte Pending => (byte)(Enabled & Requested & 0x1F);
    public bool AnyPending => Pending != 0;

    public byte ReadEnable() => (byte)(Enabled | 0xE0);
    public byte ReadRequest() => (byte)(Requested | 0xE0);

    public void WriteEnable(byte value) => Enabled = (byte)(value & 0x1F);
    public void WriteRequest(byte value) => Requested = (byte)(value & 0x1F);
    public void Request(GameBoyInterrupt interrupt) => Requested |= (byte)interrupt;
    public void Clear(GameBoyInterrupt interrupt) => Requested &= (byte)~interrupt;

    public GameBoyInterruptState CaptureState() => new(Enabled, Requested);

    public void RestoreState(GameBoyInterruptState state)
    {
        if ((state.Enabled & 0xE0) != 0 || (state.Requested & 0xE0) != 0)
            throw new ArgumentException("Invalid Game Boy interrupt state.", nameof(state));
        Enabled = state.Enabled;
        Requested = state.Requested;
    }

    public void Reset()
    {
        Enabled = 0;
        Requested = 0;
    }
}
