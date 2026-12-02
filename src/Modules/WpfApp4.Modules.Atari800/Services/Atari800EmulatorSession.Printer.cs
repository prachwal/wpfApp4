using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Atari800;
using WpfApp4.Services;

namespace WpfApp4.Modules.Atari800.Services;

public sealed partial class Atari800EmulatorSession
{
    private readonly PrinterHost _printerHost;

    public event EventHandler? PrinterChanged;

    public PrinterStatus? PrinterStatus => _printerHost.Status is { } status
        ? new PrinterStatus(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed)
        : null;

    public bool SetPrinter(string? profileId) => _printerHost.SetPrinter(profileId);
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();
    public byte[] RawPrintout() => _printerHost.RawPrintout();
    public void ClearPrintout() => _printerHost.Clear();

    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return PrintoutExporter.SavePng(RenderPrintout(), filePath);
    }

    private void AttachPrinter(PrinterProfile? profile, PrintCapture? capture)
    {
        if (_built?.Devices["d1"] is AtariSioDiskDrive drive)
            drive.Printer = profile is null || capture is null ? null : new AtariSioPrinter(capture);
    }

    private void OnPrinterHostChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);
}
