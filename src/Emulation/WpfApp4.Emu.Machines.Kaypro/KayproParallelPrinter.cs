using System.IO;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Kaypro;

/// <summary>
/// Kaypro II / 4 Centronics parallel printer latch wired to port <c>0x08</c> and system port strobe bit 3.
/// </summary>
public sealed class KayproParallelPrinter : IDevice
{
    private string? _outputPath;
    private byte _data;
    private bool _strobe;

    public string Name => "Kaypro II parallel printer";

    public bool Busy => string.IsNullOrWhiteSpace(_outputPath);

    public event Action<byte>? Printed;

    public void SetOutputPath(string? path) =>
        _outputPath = string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);

    public void WriteData(byte value) => _data = value;

    public void SetStrobe(bool asserted)
    {
        if (asserted && !_strobe && !Busy)
        {
            using FileStream output = new(_outputPath!, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            output.WriteByte(_data);
            Printed?.Invoke(_data);
        }

        _strobe = asserted;
    }

    public void Reset() => _strobe = false;

    public void Advance(long cycles) => ArgumentOutOfRangeException.ThrowIfNegative(cycles);
}
