using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Machines.Options;
using WpfApp4.Services;

namespace WpfApp4.Modules.Emulator.Services;

/// <summary>A printer or plotter on the IEC bus, next to the 1541 (device 8).</summary>
public sealed partial class C64EmulatorSession
{
    private readonly PrinterHost _printerHost;
    private IecPrinter? _printer;

    public event EventHandler? PrinterChanged;

    private void OnPrinterHostChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);

    public PrinterStatus? PrinterStatus
    {
        get
        {
            PrinterHostStatus? status = _printerHost.Status;
            PrinterProfile? profile = _printerHost.Profile;
            return status is null || profile is null
                ? null
                : new PrinterStatus(status.ProfileId, status.Name, profile.DeviceNumber, status.BytesReceived, status.Overflowed);
        }
    }

    /// <summary>Puts the printer of the profile on the bus; null takes it away.</summary>
    public bool SetPrinter(string? profileId)
    {
        lock (_sync)
        {
            PrinterProfile? profile = profileId is null ? null : PrinterProfiles.Find(profileId);
            if (profileId is not null && (profile is null || !profile.Transports.Contains(PrinterTransport.Iec))) return false;
            if (profile is not null && DiskMode == DiskEmulationMode.Exact1541) return false;
            EnsureInitializedUnsafe();
            return _printerHost.SetPrinter(profileId);
        }
    }

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();

    public byte[] RawPrintout() => _printerHost.RawPrintout();

    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return PrintoutExporter.SavePng(RenderPrintout(), filePath);
    }

    public void ClearPrintout() => _printerHost.Clear();

    private void AttachPrinterFromHost(PrinterProfile? profile, PrintCapture? capture)
    {
        DetachPrinterUnsafe();
        if (profile is null || capture is null) return;
        _printer = profile.Create(capture);
        AttachPrinterUnsafe();
    }

    /// <summary>Puts the printer on the bus of the machine that was just built; every place that builds one calls this.</summary>
    private void AttachPrinterUnsafe()
    {
        if (_printer is not null && _built?.Devices.TryGetValue("iec", out IDevice? bus) == true && bus is CbmIecBus iec)
            iec.Attach(_printer);
    }

    private void DetachPrinterUnsafe()
    {
        if (_printer is not null && _built?.Devices.TryGetValue("iec", out IDevice? bus) == true && bus is CbmIecBus iec)
            iec.Detach(_printer.PrimaryAddress);
        _printer = null;
    }

    private IReadOnlyList<PrintoutPage> RenderPrinterHost(PrinterProfile profile, PrintCapture capture) =>
        profile.Kind == PrinterKind.Commodore1520 ? _printer?.RenderPages(profile.Paper) ?? [] : capture.RenderPages(profile);
}
