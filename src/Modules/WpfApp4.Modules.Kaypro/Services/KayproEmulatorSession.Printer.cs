using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Kaypro;
using WpfApp4.Services;

namespace WpfApp4.Modules.Kaypro.Services;

/// <summary>The Kaypro's always-cabled Centronics printer, rendered as the Epson FX-80 it was sold with.</summary>
public sealed partial class KayproEmulatorSession
{
    private readonly PrinterHost _printerHost;
    private string? _printerOutputFile;

    public event EventHandler? PrinterChanged;

    private void OnPrinterHostChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);

    internal KayproBus BusForTests => (KayproBus)_built!.Devices["bus"];

    internal KayproParallelPrinter PrinterDeviceForTests => (KayproParallelPrinter)_built!.Devices["printer"];

    private KayproParallelPrinter? PrinterDevice
    {
        get
        {
            lock (_sync) return _built?.Devices["printer"] as KayproParallelPrinter;
        }
    }

    public PrinterStatus? PrinterStatus => _printerHost.Status is { } status
        ? new PrinterStatus(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed)
        : null;

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();

    public byte[] RawPrintout() => _printerHost.RawPrintout();

    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return PrintoutExporter.SavePng(RenderPrintout(), filePath);
    }

    public void ClearPrintout() => _printerHost.Clear();

    /// <summary>The host file the printer appends to, or null.</summary>
    public string? PrinterOutputFile
    {
        get { lock (_sync) return _printerOutputFile; }
    }

    /// <summary>
    /// Also writes printer output to <paramref name="filePath"/> (appended, created when missing); null detaches.
    /// A path that cannot be opened throws, so the caller can show why.
    /// </summary>
    public void SetPrinterOutputFile(string? filePath)
    {
        lock (_sync)
        {
            string? full = string.IsNullOrWhiteSpace(filePath) ? null : Path.GetFullPath(filePath);
            if (full is not null)
            {
                // Opening once proves the file is writable before the program prints, and creates it.
                using (new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { }
            }

            _printerOutputFile = full;
            PrinterDevice?.SetOutputPath(full);
        }
    }

    private void AttachPrinterFromHost(PrinterProfile? profile, PrintCapture? capture)
    {
        if (PrinterDevice is not { } printer) return;
        if (profile is null || capture is null) return;
        printer.CaptureBuffer = capture;
        printer.Capturing = true;
    }

    private void AttachPrinterUnsafe()
    {
        if (_built?.Devices["printer"] is KayproParallelPrinter printer && _printerHost.Capture is { } capture)
        {
            printer.CaptureBuffer = capture;
            printer.Capturing = true;
            printer.SetOutputPath(_printerOutputFile); // a rebuilt machine keeps the file
        }
    }
}
