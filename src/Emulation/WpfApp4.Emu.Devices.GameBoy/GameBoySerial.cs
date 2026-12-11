namespace WpfApp4.Emu.Devices.GameBoy;

public readonly record struct GameBoySerialState(byte Data, byte Control, int BitCycles, int BitsRemaining);

/// <summary>DMG serial shift register. With no linked peer, incoming bits are pulled high.</summary>
public sealed class GameBoySerial(GameBoyInterruptController interrupts)
{
    private byte _data;
    private byte _control;
    private int _bitCycles;
    private int _bitsRemaining;

    public bool TransferActive => (_control & 0x80) != 0;
    public byte ReadData() => _data;
    public byte ReadControl() => (byte)(_control | 0x7E);

    public GameBoySerialState CaptureState() => new(_data, _control, _bitCycles, _bitsRemaining);

    public void RestoreState(GameBoySerialState state)
    {
        if ((state.Control & 0x7E) != 0 || state.BitCycles is < 0 or >= 512 || state.BitsRemaining is < 0 or > 8)
            throw new ArgumentException("Invalid Game Boy serial state.", nameof(state));
        _data = state.Data;
        _control = state.Control;
        _bitCycles = state.BitCycles;
        _bitsRemaining = state.BitsRemaining;
    }

    public void WriteData(byte value) => _data = value;

    public void WriteControl(byte value)
    {
        _control = (byte)(value & 0x81);
        if (TransferActive)
        {
            _bitCycles = 0;
            _bitsRemaining = 8;
        }
        else
        {
            _bitsRemaining = 0;
        }
    }

    public void Tick()
    {
        if (!TransferActive || (_control & 1) == 0) return;
        if (++_bitCycles < 512) return;
        _bitCycles = 0;
        _data = (byte)((_data << 1) | 1);
        if (--_bitsRemaining == 0)
        {
            _control &= 0x7F;
            interrupts.Request(GameBoyInterrupt.Serial);
        }
    }

    public void Reset()
    {
        _data = _control = 0;
        _bitCycles = _bitsRemaining = 0;
    }
}
