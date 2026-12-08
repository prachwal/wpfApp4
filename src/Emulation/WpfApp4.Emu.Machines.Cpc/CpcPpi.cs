using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Ay;

namespace WpfApp4.Emu.Machines.Cpc;

/// <summary>
/// PPI 8255 w CPC: port A = magistrala danych PSG, port B = wejścia (VSYNC, marka 111, 50/60 Hz, wejście kasety),
/// port C = wiersz klawiatury, silnik i zapis kasety oraz funkcja PSG (bity 7–6).
/// Opiera się na wspólnym <see cref="Ppi8255"/> z warstwą funkcji PSG i wejść portu B CPC.
/// </summary>
public sealed class CpcPpi
{
    private const int PortBBase = 0x7E; // marka 111 (bity 1–3), /EXP = 1 (bit 5), drukarka zajęta = 1 (bit 6), 50 Hz (bit 4)
    private readonly Ppi8255 _ppi = new();
    private readonly Ay38910 _ay;
    private readonly CpcKeyboard _keyboard;
    private readonly Func<bool> _vsync;
    private readonly Func<bool> _tapeIn;
    private readonly bool _fiftyHz;
    private readonly Func<bool>? _printerBusy;
    private byte _controlWord;

    public CpcPpi(
        Ay38910 ay, CpcKeyboard keyboard, Func<bool> vsync, Func<bool> tapeIn, bool fiftyHz = true, Func<bool>? printerBusy = null)
    {
        _ay = ay;
        _keyboard = keyboard;
        _vsync = vsync;
        _tapeIn = tapeIn;
        _fiftyHz = fiftyHz;
        _printerBusy = printerBusy;
        _ppi.Out(3, 0x82); // tryb 0: A wyjście, B wejście, C wyjście
    }

    /// <summary>Zatrzask portu A (dane PSG) – do migawki.</summary>
    public byte PortA => _ppi.PortA;

    /// <summary>Zatrzask portu C (wyjście): bity 0–3 wiersz klawiatury, bit 4 silnik, bit 5 zapis kasety, bity 7–6 funkcja PSG.</summary>
    public byte PortC => _ppi.PortC;

    /// <summary>Ostatnie słowo sterujące zapisane do rejestru 3 PPI.</summary>
    public byte ControlWord => _controlWord;

    public bool MotorOn => (PortC & 0x10) != 0;
    public bool TapeOut => (PortC & 0x20) != 0;

    public byte Read(int register) => register switch
    {
        0 => _ppi.In(0),
        1 => ReadPortB(),
        2 => _ppi.In(2),
        _ => 0xFF,
    };

    public void Write(int register, byte value)
    {
        switch (register)
        {
            case 0:
                _ppi.Out(0, value);
                break;
            case 2:
                _ppi.Out(2, value);
                ApplyPortC();
                break;
            case 3:
                _controlWord = value;
                _ppi.Out(3, value);
                ApplyPortC();
                break;
        }
    }

    public void Reset()
    {
        _ppi.Reset();
        _ppi.Out(3, 0x82);
        _controlWord = 0;
        _ay.PortAInput = _keyboard.ReadRow(0);
    }

    public CpcPpiState CaptureState() => new(
        PortA,
        ReadPortB(),
        PortC,
        _controlWord,
        MotorOn,
        TapeOut,
        PortC & 0x0F);

    public void RestoreState(CpcPpiState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _ppi.Reset();
        _ppi.Out(3, (state.ControlWord & 0x80) != 0 ? state.ControlWord : (byte)0x82);
        _ppi.PortAInput = state.PortA;
        _ppi.Out(0, state.PortA);
        _ppi.Out(2, state.PortC);
        _controlWord = state.ControlWord;
        _ay.PortAInput = _keyboard.ReadRow(PortC & 0x0F);
    }

    private byte ReadPortB()
    {
        var value = PortBBase | (_vsync() ? 0x01 : 0) | (_tapeIn() ? 0x80 : 0);
        if (!_fiftyHz) value &= ~0x10;
        if (!(_printerBusy?.Invoke() ?? true)) value &= ~0x40;
        _ppi.PortBInput = (byte)value;
        return _ppi.In(1);
    }

    // Każda zmiana portu C: wiersz klawiatury dla PSG, potem funkcja PSG (00 nic, 01 odczyt, 10 zapis, 11 zatrzask adresu).
    private void ApplyPortC()
    {
        _ay.PortAInput = _keyboard.ReadRow(PortC & 0x0F);
        switch ((PortC >> 6) & 3)
        {
            case 1:
                var ayValue = _ay.ReadRegister(_ay.SelectedRegister);
                _ppi.PortAInput = ayValue;
                _ppi.Out(0, ayValue);
                break;
            case 2:
                _ay.WriteRegister(_ay.SelectedRegister, PortA);
                break;
            case 3:
                _ay.Out(0, (byte)(PortA & 0x0F)); // port parzysty w AY = wybór rejestru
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
