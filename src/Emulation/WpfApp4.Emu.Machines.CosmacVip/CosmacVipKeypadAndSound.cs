using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.CosmacVip;

/// <summary>
/// COSMAC VIP 16-key hex keypad and Q-line audio beeper.
/// </summary>
public sealed class CosmacVipKeypadAndSound : IDevice
{
    private byte _selectedRow;
    private byte _pressedKey = 0xFF; // 0xFF = no key
    private bool _ef3State = true;   // High when no key pressed, low when key pressed

    public string Name => "COSMAC VIP Keypad and Sound";
    public byte SelectedRow => _selectedRow;
    public byte PressedKey => _pressedKey;
    public bool Ef3State => _ef3State;

    public void SetKeyPressed(byte key)
    {
        _pressedKey = key <= 0x0F ? key : (byte)0xFF;
        UpdateEf3();
    }

    public void ReleaseKey()
    {
        _pressedKey = 0xFF;
        UpdateEf3();
    }

    private void UpdateEf3() => _ef3State = _pressedKey == 0xFF;

    public byte Read(ushort port) => _pressedKey != 0xFF ? _pressedKey : (byte)0x00;

    public void Write(ushort port, byte value)
    {
        // OUT 2 latches row/column selection for keypad scanning
        _selectedRow = value;
        UpdateEf3();
    }

    public void Advance(long cycles)
    {
    }

    public void Reset()
    {
        _selectedRow = 0;
        _pressedKey = 0xFF;
        _ef3State = true;
    }
}
