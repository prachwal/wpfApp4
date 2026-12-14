using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Pc;

public sealed record PcLptPrinterState(PrintCaptureState? CaptureBuffer);

/// <summary>
/// A Centronics printer on LPT1: every byte the program strobes out of 378h is printed. The shared printer host supplies
/// the <see cref="PrintCapture"/> (<see cref="CaptureBuffer"/>) that keeps the job for the preview; a host file, when set,
/// is appended to as the program prints (the Kaypro printer does the same).
/// </summary>
public sealed class PcLptPrinter : IDevice
{
    private string? _outputPath;

    public PcLptPrinter(ParallelPort port)
    {
        ArgumentNullException.ThrowIfNull(port);
        port.Printed += OnPrinted;
    }

    public string Name => "IBM PC LPT1 printer";

    /// <summary>The job the printer keeps; null while no printer profile is chosen (the bytes then go nowhere).</summary>
    public PrintCapture? CaptureBuffer { get; set; }

    /// <summary>The host file the printer appends to, or null.</summary>
    public string? OutputPath => _outputPath;
    public bool CanCaptureState => _outputPath is null;

    public PcLptPrinterState CaptureState()
    {
        if (!CanCaptureState) throw new NotSupportedException("Nie można zapisać drukarki LPT z aktywnym plikiem wyjściowym.");
        return new PcLptPrinterState(CaptureBuffer?.CaptureState());
    }

    public static void ValidateState(PcLptPrinterState state, bool captureBufferAttached)
    {
        ArgumentNullException.ThrowIfNull(state);
        if ((state.CaptureBuffer is not null) != captureBufferAttached)
            throw new InvalidDataException("Stan drukarki pochodzi z innej konfiguracji przechwytywania.");
        if (state.CaptureBuffer is { } capture && (capture.MaxBytes < 1 || capture.Bytes.Length > capture.MaxBytes))
            throw new InvalidDataException("Stan drukarki ma nieprawidłowy limit lub rozmiar bufora.");
    }

    public void RestoreState(PcLptPrinterState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!CanCaptureState) throw new NotSupportedException("Nie można odtworzyć drukarki LPT do aktywnego pliku wyjściowego.");
        ValidateState(state, CaptureBuffer is not null);
        if (state.CaptureBuffer is not null) CaptureBuffer!.RestoreState(state.CaptureBuffer);
    }

    /// <summary>Sets the file the printer appends to; null detaches it. Called from the host thread.</summary>
    public void SetOutputPath(string? path) => _outputPath = string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);

    public void Advance(long cycles) { }

    public void Reset() { }

    // perf-todo: opens the file for each printed byte (a printer is a few bytes per second, not hot); keep one stream open if jobs get large.
    private void OnPrinted(byte value)
    {
        if (_outputPath is not null)
        {
            using FileStream output = new(_outputPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            output.WriteByte(value);
        }

        _ = CaptureBuffer?.Add(value);
    }
}
