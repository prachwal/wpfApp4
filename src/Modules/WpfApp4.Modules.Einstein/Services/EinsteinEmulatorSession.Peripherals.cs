using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Einstein;
using WpfApp4.Services;

namespace WpfApp4.Modules.Einstein.Services;

public sealed partial class EinsteinEmulatorSession
{
    private readonly SerialSocket _serial = new();
    private readonly PrinterHost _printerHost;
    private PrintCapture? _printCapture;
    public SerialSocket SerialSocket => _serial;
    public PrinterStatus? PrinterStatus => _printerHost.Status is { } status
        ? new(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed) : null;
    public bool SetPrinter(string? id) => _printerHost.SetPrinter(id);
    public byte[] RawPrintout() => _printerHost.RawPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();
    public void ClearPrintout() => _printerHost.Clear();
    public IReadOnlyList<string> SavePrintout(string path) => PrintoutExporter.SavePng(RenderPrintout(), path);
    private void ServeSerialUnsafe()
    {
        EinsteinBus bus = _machine.Bus;
        _serial.Serve(bus, received =>
        {
            bus.SerialTransmitted += received;
            return () => bus.SerialTransmitted -= received;
        }, bus.ReceiveSerial);
    }
}
