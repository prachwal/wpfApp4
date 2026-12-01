using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Machines.Options;
using WpfApp4.Services;

namespace WpfApp4.Modules.Emulator.Services;

/// <summary>A printer or plotter on the IEC bus, next to the 1541 (device 8).</summary>
public sealed partial class C64EmulatorSession
{
    private PrinterProfile? _printerProfile;
    private IecPrinter? _printer;

    public PrinterStatus? PrinterStatus
    {
        get
        {
            lock (_sync)
            {
                return _printer is null || _printerProfile is null
                    ? null
                    : new PrinterStatus(_printerProfile.Id, _printerProfile.Name, _printerProfile.DeviceNumber, _printer.BytesReceived, _printer.Overflowed);
            }
        }
    }

    /// <summary>
    /// Puts the printer of the profile on the bus, replacing the one already there; null takes it away. False for an unknown profile
    /// and in the exact 1541 mode, where the bus is driven line by line and has no byte-level devices.
    /// </summary>
    public bool SetPrinter(string? profileId)
    {
        lock (_sync)
        {
            PrinterProfile? profile = profileId is null ? null : PrinterProfiles.Find(profileId);
            if (profileId is not null && profile is null) return false;
            if (profile is not null && DiskMode == DiskEmulationMode.Exact1541) return false;
            EnsureInitializedUnsafe();
            DetachPrinterUnsafe();
            if (profile is null) return true;
            _printerProfile = profile;
            _printer = profile.Create();
            AttachPrinterUnsafe();
            return true;
        }
    }

    /// <summary>The pages of everything printed so far, drawn now; empty when nothing was printed.</summary>
    public IReadOnlyList<PrintoutPage> RenderPrintout()
    {
        IecPrinter? printer;
        PrinterProfile? profile;
        lock (_sync)
        {
            printer = _printer;
            profile = _printerProfile;
        }

        return printer is null || profile is null || printer.BytesReceived == 0 ? [] : printer.RenderPages(profile.Paper);
    }

    /// <summary>The bytes the printer received.</summary>
    public byte[] RawPrintout()
    {
        IecPrinter? printer;
        lock (_sync) printer = _printer;
        return printer?.RawData() ?? [];
    }

    /// <summary>Writes one PNG per page next to <paramref name="filePath"/> (<c>name-0001.png</c>...); empty when nothing was printed.</summary>
    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return PrintoutExporter.SavePng(RenderPrintout(), filePath);
    }

    public void ClearPrintout()
    {
        IecPrinter? printer;
        lock (_sync) printer = _printer;
        printer?.Clear();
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
        _printerProfile = null;
    }
}
