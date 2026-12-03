using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Kaypro;

/// <summary>
/// Kaypro II / 4 Centronics parallel printer latch wired to port <c>0x08</c>; the strobe is bit 4 of system port <c>0x1C</c> and the ready flag bit 3 of it.
/// It is ready (not busy) when it has an output file or when <see cref="Capturing"/> keeps the bytes in memory.
/// </summary>
public sealed class KayproParallelPrinter : IDevice
{
    /// <summary>Default limit of a captured job, so that a program that prints forever cannot use all memory.</summary>
    public const int DefaultCaptureLimit = 4 * 1024 * 1024;

    private PrintCapture _capture = new();
    private string? _outputPath;
    private byte _data;
    private bool _strobe;

    public string Name => "Kaypro II parallel printer";

    internal PrintCapture CaptureBuffer
    {
        get => _capture;
        set => _capture = value ?? throw new ArgumentNullException(nameof(value));
    }

    public bool Busy => string.IsNullOrWhiteSpace(_outputPath) && !Capturing;

    /// <summary>Keeps every printed byte in memory (see <see cref="CapturedData"/>); the printer is then ready without a file.</summary>
    public bool Capturing { get; set; }

    public int CaptureLimit { get => _capture.MaxBytes; set => _capture.MaxBytes = value; }

    /// <summary>True when a byte was dropped because the capture was full.</summary>
    public bool CaptureOverflowed => _capture.Overflowed;

    public int CapturedBytes
    {
        get => _capture.Count;
    }

    public event Action<byte>? Printed;

    public byte[] CapturedData()
    {
        return _capture.ToArray();
    }

    /// <summary>Forgets the captured job, as tearing off the paper.</summary>
    public void ClearCapture()
    {
        _capture.Clear();
    }

    public void SetOutputPath(string? path) =>
        _outputPath = string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);

    public void WriteData(byte value) => _data = value;

    public void SetStrobe(bool asserted)
    {
        if (asserted && !_strobe && !Busy)
        {
            if (_outputPath is not null)
            {
                // perf-todo: opens the file for every printed byte (a printer is a few bytes per second, not hot); keep one stream open if jobs get large.
                using FileStream output = new(_outputPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                output.WriteByte(_data);
            }
            if (Capturing) Capture(_data);
            Printed?.Invoke(_data);
        }

        _strobe = asserted;
    }

    private void Capture(byte value) => _capture.Add(value);

    public void Reset() => _strobe = false;

    public void Advance(long cycles) => ArgumentOutOfRangeException.ThrowIfNegative(cycles);
}
