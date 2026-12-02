using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Cpc;

/// <summary>CPC Centronics output: bit 7 drives inverted /STROBE, and D0-D6 carry the captured data.</summary>
public sealed class CpcPrinter : IDevice
{
    private PrintCapture? _capture;
    private bool _strobeHigh;

    public string Name => "CPC printer port";

    public bool IsBusy => _capture is null;

    public void Attach(PrintCapture? capture) => _capture = capture;

    public void Write(byte value)
    {
        bool strobeHigh = (value & 0x80) != 0;
        if (strobeHigh && !_strobeHigh)
        {
            _capture?.Add((byte)(value & 0x7F));
        }

        _strobeHigh = strobeHigh;
    }

    public void Reset() => _strobeHigh = false;

    public void Advance(long cycles) { }
}
