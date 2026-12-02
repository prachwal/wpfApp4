using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Trs80;
using WpfApp4.Services;

namespace WpfApp4.Modules.Trs80.Services;

public sealed partial class Trs80EmulatorSession
{
    private readonly PrinterHost _printerHost;

    public event EventHandler? PrinterChanged;

    internal Trs80Printer PrinterForTests => _printer;

    public PrinterStatus? PrinterStatus => HasExpansionInterface && _printerHost.Status is { } status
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

    private void AttachPrinter(PrinterProfile? profile, PrintCapture? capture) => _printer.Attach(capture);

    private void OnPrinterHostChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);
}
