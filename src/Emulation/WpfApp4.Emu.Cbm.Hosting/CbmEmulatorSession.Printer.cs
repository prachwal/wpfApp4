using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Services;

namespace WpfApp4.Emu.Cbm.Hosting;

/// <summary>A printer or plotter on the IEC bus, next to the 1541 (device 8), for machines that have that bus.</summary>
public abstract partial class CbmEmulatorSession
{
    private readonly PrinterHost _printerHost;
    private IecPrinter? _printer;

    public event EventHandler? PrinterChanged;

    private void OnPrinterHostChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>True for a machine on the IEC bus (VIC-20, Plus/4); the PET uses IEEE-488.</summary>
    public virtual bool SupportsIecPrinter => false;

    public virtual bool SupportsIeeePrinter => false;

    public bool SupportsPrinter => SupportsIecPrinter || SupportsIeeePrinter;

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

    public bool SetPrinter(string? profileId)
    {
        lock (Sync)
        {
            PrinterProfile? profile = profileId is null ? null : PrinterProfiles.Find(profileId);
            if (profileId is not null && (profile is null || !profile.Transports.Contains(PrinterTransport))) return false;
            if (profile is not null && !SupportsPrinter) return false;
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
        AttachPrinterDeviceUnsafe(profile, capture);
    }

    private void AttachPrinterUnsafe()
    {
        if (_printerHost.Profile is { } profile && _printerHost.Capture is { } capture)
            AttachPrinterDeviceUnsafe(profile, capture);
    }

    private void DetachPrinterUnsafe()
    {
        DetachPrinterDeviceUnsafe();
        _printer = null;
    }

    protected virtual void AttachPrinterDeviceUnsafe(PrinterProfile profile, PrintCapture capture)
    {
        _printer = profile.Create(capture);
        if (_built?.Devices.TryGetValue("iec", out IDevice? bus) == true && bus is CbmIecBus iec)
            iec.Attach(_printer);
    }

    protected virtual void DetachPrinterDeviceUnsafe()
    {
        if (_printer is not null && _built?.Devices.TryGetValue("iec", out IDevice? bus) == true && bus is CbmIecBus iec)
            iec.Detach(_printer.PrimaryAddress);
    }

    private IReadOnlyList<PrintoutPage> RenderPrinterHost(PrinterProfile profile, PrintCapture capture) =>
        profile.Kind == PrinterKind.Commodore1520 ? _printer?.RenderPages(profile.Paper) ?? [] : capture.RenderPages(profile);
}
