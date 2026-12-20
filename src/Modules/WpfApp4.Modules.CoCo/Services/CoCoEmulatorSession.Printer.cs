using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.CoCo;
using WpfApp4.Services;

namespace WpfApp4.Modules.CoCo.Services;

public sealed partial class CoCoEmulatorSession
{
    private readonly PrinterHost _printerHost;
    private PrintCapture? _printerCapture;
    public PrinterStatus? PrinterStatus => _selectedProfileId == CoCoMachine.Dragon32Profile && _printerHost.Status is { } status
        ? new PrinterStatus(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed) : null;
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();
    public byte[] RawPrintout() => _printerHost.RawPrintout();
    public IReadOnlyList<string> SavePrintout(string path) => PrintoutExporter.SavePng(RenderPrintout(), path);
    public void ClearPrintout() => _printerHost.Clear();
}
