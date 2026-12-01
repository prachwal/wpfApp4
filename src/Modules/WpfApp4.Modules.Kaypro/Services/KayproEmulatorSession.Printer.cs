using System.IO;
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

    /// <summary>Writes one PNG per page next to <paramref name="filePath"/> (<c>name-0001.png</c>...); empty when nothing was printed.</summary>
    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (PrinterDevice is not { } printer || printer.CapturedBytes == 0) return [];
        using var input = new MemoryStream(printer.CapturedData());
        using RenderResult result = PrinterInterpreter.Render(input, new RenderOptions(PrinterKind.Fx80, Dpi: 150));
        string full = Path.GetFullPath(filePath);
        string directory = Path.GetDirectoryName(full)!;
        string stem = Path.GetFileNameWithoutExtension(full);
        Directory.CreateDirectory(directory);
        var files = new List<string>();
        for (int index = 0; index < result.Pages.Count; index++)
        {
            string file = Path.Combine(directory, $"{stem}-{index + 1:D4}.png");
            using FileStream stream = new(file, FileMode.Create, FileAccess.Write);
            result.Pages[index].WritePng(stream);
            files.Add(file);
        }
        return files;
    }

    public void ClearPrintout() => PrinterDevice?.ClearCapture();
}
