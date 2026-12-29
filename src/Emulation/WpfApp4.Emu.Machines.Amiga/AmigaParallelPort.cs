using System.Text;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Amiga;

public enum AmigaParallelDevice
{
    None = 0,
    FourPlayerAdapter = 1,
    Printer = 2
}

/// <summary>
/// Classic Amiga parallel port (CIA-A PRB data lines + CIA-B PRA BUSY/POUT/SEL) supporting the
/// standard 4-player joystick adapter (Classical/Protovision/Individual Computers wiring) and
/// Centronics printer output with delayed /ACK handshake on CIA-A /FLAG:
/// Player 3 directions on PRB bits 0..3 (up, down, left, right, active-low), Fire on CIA-B PRA bit 2 (/SEL).
/// Player 4 directions on PRB bits 4..7 (up, down, left, right, active-low), Fire on CIA-B PRA bit 1 (/POUT).
/// Printer status on CIA-B PRA (active-HIGH): bit 0 = BUSY, bit 1 = POUT, bit 2 = SEL.
/// </summary>
public sealed class AmigaParallelPort
{
    public const int MaxPrinterOutputLength = 64 * 1024;
    /// <summary>Delayed /ACK pulse after CIA-A PRB write (~14 us at 709 kHz E-clock).</summary>
    public const int AckDelayEClocks = 10;

    private AmigaParallelDevice _device;
    private byte _dataLines = 0xFF;
    private byte _statusLines = 0xFF; // bit 0=BUSY, bit 1=POUT, bit 2=SEL (active-low fire pins in 4-player mode)
    private readonly StringBuilder _printerOutput = new();
    private int _printerByteCount;
    private PrintCapture? _printerCapture;
    private bool _printerBusy;
    private int _ackDelayEClocks;

    public event Action? StatusChanged;

    public AmigaParallelDevice Device
    {
        get => _device;
        set
        {
            if (_device == value) return;
            _device = value;
            if (value != AmigaParallelDevice.FourPlayerAdapter) { _dataLines = 0xFF; _statusLines = 0xFF; }
            if (value != AmigaParallelDevice.Printer) { _printerBusy = false; _ackDelayEClocks = 0; }
            StatusChanged?.Invoke();
        }
    }

    public byte DataLines => _device == AmigaParallelDevice.None ? (byte)0xFF : _dataLines;

    public byte StatusLines => _device switch
    {
        AmigaParallelDevice.None => 0xFF,
        AmigaParallelDevice.Printer => (_printerBusy || (_printerCapture?.Overflowed ?? false)) ? (byte)0xFD : (byte)0xFC,
        _ => _statusLines
    };

    public string PrinterOutput => _printerOutput.ToString();
    public int PrinterByteCount => _printerByteCount;
    public PrintCapture? PrinterCapture => _printerCapture;

    public void SetPrinterCapture(PrintCapture? capture)
    {
        if (ReferenceEquals(_printerCapture, capture)) return;
        if (_printerCapture is not null) _printerCapture.Changed -= OnCaptureChanged;
        _printerCapture = capture;
        if (_printerCapture is not null) _printerCapture.Changed += OnCaptureChanged;
        StatusChanged?.Invoke();
    }

    public void WriteDataByte(byte value)
    {
        if (_device != AmigaParallelDevice.Printer) return;
        _printerCapture?.Add(value);
        _printerByteCount++;
        if (_printerOutput.Length >= MaxPrinterOutputLength)
            _printerOutput.Remove(0, _printerOutput.Length - MaxPrinterOutputLength + 1);
        char ch = value is 0x09 or 0x0A or 0x0D || (value >= 0x20 && value <= 0x7E) || value >= 0xA0
            ? (char)value
            : '.';
        _printerOutput.Append(ch);
        _printerBusy = true;
        _ackDelayEClocks = AckDelayEClocks;
        StatusChanged?.Invoke();
    }

    /// <summary>Advances the delayed Centronics /ACK countdown. Returns true when CIA-A /FLAG should pulse.</summary>
    public bool AdvanceEClock(int ticks)
    {
        if (_ackDelayEClocks <= 0) return false;
        _ackDelayEClocks -= ticks;
        if (_ackDelayEClocks > 0) return false;
        _ackDelayEClocks = 0;
        _printerBusy = false;
        StatusChanged?.Invoke();
        return _device == AmigaParallelDevice.Printer;
    }

    public void ClearPrinterOutput()
    {
        _printerOutput.Clear();
        _printerByteCount = 0;
    }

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
        _printerBusy = false;
        _ackDelayEClocks = 0;
        StatusChanged?.Invoke();
    }

    private void OnCaptureChanged() => StatusChanged?.Invoke();
}
