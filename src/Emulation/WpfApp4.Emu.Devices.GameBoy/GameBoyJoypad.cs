namespace WpfApp4.Emu.Devices.GameBoy;

public readonly record struct GameBoyJoypadState(GameBoyButtons Buttons, byte Select);

[Flags]
public enum GameBoyButtons : byte
{
    None = 0,
    A = 1,
    B = 2,
    Select = 4,
    Start = 8,
    Right = 16,
    Left = 32,
    Up = 64,
    Down = 128
}

/// <summary>DMG P1 register; button bits are active-low and selected in two groups.</summary>
public sealed class GameBoyJoypad(GameBoyInterruptController interrupts)
{
    private GameBoyButtons _buttons;
    private byte _select = 0x30;

    public GameBoyButtons Buttons => _buttons;

    public GameBoyJoypadState CaptureState() => new(_buttons, _select);

    public void RestoreState(GameBoyJoypadState state)
    {
        if ((state.Select & 0xCF) != 0)
            throw new ArgumentException("Invalid Game Boy joypad state.", nameof(state));
        _buttons = state.Buttons;
        _select = state.Select;
    }

    public byte Read() => (byte)(0xC0 | _select | LowNibble());

    public void Write(byte value)
    {
        var old = LowNibble();
        _select = (byte)(value & 0x30);
        CheckFallingEdge(old);
    }

    public void SetButtons(GameBoyButtons buttons)
    {
        var old = LowNibble();
        _buttons = buttons;
        CheckFallingEdge(old);
    }

    public void Reset()
    {
        _buttons = GameBoyButtons.None;
        _select = 0x30;
    }

    private byte LowNibble()
    {
        var low = 0x0F;
        if ((_select & 0x10) == 0)
        {
            if ((_buttons & GameBoyButtons.Right) != 0) low &= ~1;
            if ((_buttons & GameBoyButtons.Left) != 0) low &= ~2;
            if ((_buttons & GameBoyButtons.Up) != 0) low &= ~4;
            if ((_buttons & GameBoyButtons.Down) != 0) low &= ~8;
        }
        if ((_select & 0x20) == 0)
        {
            if ((_buttons & GameBoyButtons.A) != 0) low &= ~1;
            if ((_buttons & GameBoyButtons.B) != 0) low &= ~2;
            if ((_buttons & GameBoyButtons.Select) != 0) low &= ~4;
            if ((_buttons & GameBoyButtons.Start) != 0) low &= ~8;
        }
        return (byte)low;
    }

    private void CheckFallingEdge(byte previous)
    {
        var current = LowNibble();
        if ((previous & ~current & 0x0F) != 0) interrupts.Request(GameBoyInterrupt.Joypad);
    }
}
