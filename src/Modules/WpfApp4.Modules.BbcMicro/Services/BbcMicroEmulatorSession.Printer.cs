using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Services;

namespace WpfApp4.Modules.BbcMicro.Services;

public sealed partial class BbcMicroEmulatorSession
{
    private readonly PrinterHost _printerHost;
    private PrintCapture? _printCapture;
    public PrinterStatus? PrinterStatus => _printerHost.Status is { } status
        ? new(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed)
        : null;
    public bool SetPrinter(string? id) => _printerHost.SetPrinter(id);
    public byte[] RawPrintout() => _printerHost.RawPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();
    public void ClearPrintout() => _printerHost.Clear();
    public IReadOnlyList<string> SavePrintout(string path) => PrintoutExporter.SavePng(RenderPrintout(), path);
}
