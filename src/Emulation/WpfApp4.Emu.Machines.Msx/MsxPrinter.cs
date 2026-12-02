using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Msx;

/// <summary>MSX parallel printer: data at port 91h, active-low STROBE at bit 0 of port 90h, BUSY at bit 1.</summary>
public sealed class MsxPrinter : IDevice
{
    private PrintCapture? _capture;
    private byte _data;
    private bool _strobeHigh = true;

    public string Name => "MSX printer port";

    public bool IsBusy => _capture is null;

    public void Attach(PrintCapture? capture) => _capture = capture;

    public byte ReadStatus() => IsBusy ? (byte)0xFF : (byte)0xFD;

    public void WriteData(byte value) => _data = value;

    public void WriteStrobe(byte value)
    {
        bool strobeHigh = (value & 1) != 0;
        if (_strobeHigh && !strobeHigh)
        {
            _capture?.Add(_data);
        }

        _strobeHigh = strobeHigh;
    }

    public void Reset()
    {
        _data = 0;
        _strobeHigh = true;
    }

    public void Advance(long cycles) { }
}
