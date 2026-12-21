using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Services;

namespace WpfApp4.Modules.SordM5.Services;

public sealed partial class SordM5EmulatorSession
{
    private readonly PrinterHost _printerHost;
    public event EventHandler? PrinterChanged;
    public PrinterStatus? PrinterStatus => _printerHost.Status is { } s
        ? new PrinterStatus(s.ProfileId, s.Name, null, s.BytesReceived, s.Overflowed) : null;
    public bool SetPrinter(string? id) => _printerHost.SetPrinter(id);
    public byte[] RawPrintout() => _printerHost.RawPrintout();
    public void ClearPrintout() => _printerHost.Clear();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();
    public IReadOnlyList<string> SavePrintout(string path) => PrintoutExporter.SavePng(RenderPrintout(), path);
    private void AttachPrinter(PrinterProfile? profile, PrintCapture? capture)
    {
        lock (_sync)
        {
            _machine.Bus.PrinterByteWritten = capture is null ? null : b => capture.Add(b);
            _machine.Bus.PrinterReady = capture is not null;
        }
    }
    private void OnPrinterChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);
}
