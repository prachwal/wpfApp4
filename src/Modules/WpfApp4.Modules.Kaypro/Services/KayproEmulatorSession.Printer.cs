using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Kaypro;
using WpfApp4.Services;

namespace WpfApp4.Modules.Kaypro.Services;

/// <summary>
/// The Centronics printer of the Kaypro. It is always cabled: the bytes the CP/M program prints are kept and rendered
/// as an Epson FX-80 (the printer the Kaypro was sold with), so that a program that prints does not wait for a busy printer.
/// </summary>
public sealed partial class KayproEmulatorSession
{
    private const string PrinterProfileId = "fx80";

    internal KayproBus BusForTests => (KayproBus)_built!.Devices["bus"];

    internal KayproParallelPrinter PrinterDeviceForTests => (KayproParallelPrinter)_built!.Devices["printer"];

    private KayproParallelPrinter? PrinterDevice
    {
        get
        {
            lock (_sync) return _built?.Devices["printer"] as KayproParallelPrinter;
        }
    }

    public PrinterStatus? PrinterStatus =>
        PrinterDevice is { } printer
            ? new PrinterStatus(PrinterProfileId, PrinterProfiles.Find(PrinterProfileId)!.Name, null, printer.CapturedBytes, printer.CaptureOverflowed)
            : null;

    /// <summary>The pages of everything printed so far, drawn now; empty when nothing was printed.</summary>
    public IReadOnlyList<PrintoutPage> RenderPrintout()
    {
        if (PrinterDevice is not { } printer || printer.CapturedBytes == 0) return [];
        const int dpi = 150;
        using var input = new MemoryStream(printer.CapturedData());
        using RenderResult result = PrinterInterpreter.Render(input, new RenderOptions(PrinterKind.Fx80, Dpi: dpi));
        return PrintoutPages.From(result, dpi);
    }

    /// <summary>The bytes the printer received.</summary>
    public byte[] RawPrintout() => PrinterDevice?.CapturedData() ?? [];

    /// <summary>Writes one PNG per page next to <paramref name="filePath"/> (<c>name-0001.png</c>...); empty when nothing was printed.</summary>
    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return PrintoutExporter.SavePng(RenderPrintout(), filePath);
    }

    public void ClearPrintout() => PrinterDevice?.ClearCapture();
}
