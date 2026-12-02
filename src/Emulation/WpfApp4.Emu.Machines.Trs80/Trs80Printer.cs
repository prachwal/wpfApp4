using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Trs80;

/// <summary>Model I parallel printer data register. Level II ROM polls for status $30 before writing at $37E8.</summary>
public sealed class Trs80Printer : IDevice
{
    private PrintCapture? _capture;

    public string Name => "TRS-80 printer";

    public void Attach(PrintCapture? capture) => _capture = capture;

    public byte ReadStatus() => _capture is null ? (byte)0xFF : (byte)0x30;

    public void Write(byte value) => _capture?.Add(value);

    public void Reset() { }

    public void Advance(long cycles) { }
}
