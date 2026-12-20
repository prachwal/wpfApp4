using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Services;

namespace WpfApp4.Modules.Oric.Services;

public sealed partial class OricEmulatorSession
{
    private readonly PrinterHost _printerHost;
    private PrintCapture? _printerCapture;

    public event EventHandler? PrinterChanged;
    public PrinterStatus? PrinterStatus => _printerHost.Status is { } status
        ? new PrinterStatus(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed)
        : null;
    public bool SetPrinter(string? id) => _printerHost.SetPrinter(id);
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();
    public byte[] RawPrintout() => _printerHost.RawPrintout();
    public IReadOnlyList<string> SavePrintout(string path) => PrintoutExporter.SavePng(RenderPrintout(), path);
    public void ClearPrintout() => _printerHost.Clear();
    private void OnPrinterChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);
}
