using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Msx;
using WpfApp4.Services;

namespace WpfApp4.Modules.Msx.Services;

public sealed partial class MsxEmulatorSession
{
    private readonly PrinterHost _printerHost;

    public event EventHandler? PrinterChanged;

    public PrinterStatus? PrinterStatus => _printerHost.Status is { } status
        ? new PrinterStatus(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed)
        : null;

    public bool SetPrinter(string? profileId) => _printerHost.SetPrinter(profileId);

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();

    public byte[] RawPrintout() => _printerHost.RawPrintout();

    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return PrintoutExporter.SavePng(RenderPrintout(), filePath);
    }

    public void ClearPrintout() => _printerHost.Clear();

    internal MsxPrinter PrinterForTests => _printer;

    private void AttachPrinter(PrinterProfile? profile, PrintCapture? capture) => _printer.Attach(capture);

    private void OnPrinterHostChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);
}
