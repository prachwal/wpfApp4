using WpfApp4.Emu.Devices.Ay;

namespace WpfApp4.Emu.Machines.Cpc;

/// <summary>
/// PPI 8255 w CPC: port A = magistrala danych PSG, port B = wejścia (VSYNC, marka 111, 50/60 Hz, wejście kasety),
/// port C = wiersz klawiatury, silnik i zapis kasety oraz funkcja PSG (bity 7–6).
/// Własny układ (nie <c>Devices.Pc.Ppi8255</c>, bo Retro nie ciągnie PC). Porty A/C to zatrzaski: kierunek nie jest egzekwowany.
/// </summary>
public sealed class CpcPpi(
    Ay38910 ay, CpcKeyboard keyboard, Func<bool> vsync, Func<bool> tapeIn, bool fiftyHz = true, Func<bool>? printerBusy = null)
{
    private const int PortBBase = 0x7E; // marka 111 (bity 1–3), /EXP = 1 (bit 5), drukarka zajęta = 1 (bit 6), 50 Hz (bit 4)
    private byte _portA;
    private byte _controlWord;

    /// <summary>Zatrzask portu A (dane PSG) – do migawki.</summary>
    public byte PortA => _portA;

    /// <summary>Zatrzask portu C (wyjście): bity 0–3 wiersz klawiatury, bit 4 silnik, bit 5 zapis kasety, bity 7–6 funkcja PSG.</summary>
    public byte PortC { get; private set; }

    /// <summary>Ostatnie słowo sterujące zapisane do rejestru 3 PPI.</summary>
    public byte ControlWord => _controlWord;

    public bool MotorOn => (PortC & 0x10) != 0;
    public bool TapeOut => (PortC & 0x20) != 0;

    public byte Read(int register) => register switch
    {
        0 => _portA,
        1 => ReadPortB(),
        2 => PortC, // uproszczenie: bity wejściowe portu C nie są czytane z zewnątrz
        _ => 0xFF,
    };

    public void Write(int register, byte value)
    {
        switch (register)
        {
            case 0:
                _portA = value;
                break;
            case 2:
                PortC = value;
                ApplyPortC();
                break;
            case 3:
                WriteControl(value);
                break;
        }
    }

    public void Reset()
    {
        _portA = 0;
        PortC = 0;
        _controlWord = 0;
        ay.PortAInput = keyboard.ReadRow(0);
    }

    public CpcPpiState CaptureState() => new(
        _portA,
        ReadPortB(),
        PortC,
        _controlWord,
        MotorOn,
        TapeOut,
        PortC & 0x0F);

    public void RestoreState(CpcPpiState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _portA = state.PortA;
        PortC = state.PortC;
        _controlWord = state.ControlWord;
        ay.PortAInput = keyboard.ReadRow(PortC & 0x0F);
    }

    private byte ReadPortB()
    {
        var value = PortBBase | (vsync() ? 0x01 : 0) | (tapeIn() ? 0x80 : 0);
        if (!fiftyHz) value &= ~0x10;
        if (!(printerBusy?.Invoke() ?? true)) value &= ~0x40;
        return (byte)value;
    }

    // Słowo sterujące: bit 7 = tryb (zeruje zatrzaski), bit 7 = 0 = ustaw/zeruj bit portu C ((v >> 1) & 7; wartość v & 1).
    private void WriteControl(byte value)
    {
        _controlWord = value;
        if ((value & 0x80) != 0)
        {
            _portA = 0;
            PortC = 0;
        }
        else
        {
            var bit = (value >> 1) & 7;
            PortC = (value & 1) != 0 ? (byte)(PortC | (1 << bit)) : (byte)(PortC & ~(1 << bit));
        }

        ApplyPortC();
    }

    // Każda zmiana portu C: wiersz klawiatury dla PSG, potem funkcja PSG (00 nic, 01 odczyt, 10 zapis, 11 zatrzask adresu).
    private void ApplyPortC()
    {
        ay.PortAInput = keyboard.ReadRow(PortC & 0x0F);
        switch ((PortC >> 6) & 3)
        {
            case 1:
                _portA = ay.ReadRegister(ay.SelectedRegister);
                break;
            case 2:
                ay.WriteRegister(ay.SelectedRegister, _portA);
                break;
            case 3:
                ay.Out(0, (byte)(_portA & 0x0F)); // port parzysty w AY = wybór rejestru
                break;
        }
    }
}

public sealed record CpcPpiState(
    byte PortA,
    byte PortB,
    byte PortC,
    byte ControlWord,
    bool MotorOn,
    bool TapeOut,
    int KeyboardRow);
