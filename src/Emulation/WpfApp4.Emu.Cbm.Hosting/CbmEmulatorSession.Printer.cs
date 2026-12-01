using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Services;

namespace WpfApp4.Emu.Cbm.Hosting;

/// <summary>A printer or plotter on the IEC bus, next to the 1541 (device 8), for the machines that have that bus.</summary>
public abstract partial class CbmEmulatorSession
{
    private PrinterProfile? _printerProfile;
    private IecPrinter? _printer;

    /// <summary>True for a machine on the IEC bus (VIC-20, Plus/4); the PET uses IEEE-488 and keeps this false.</summary>
    public virtual bool SupportsIecPrinter => false;

    public PrinterStatus? PrinterStatus
    {
        get
        {
            lock (Sync)
            {
                return _printer is null || _printerProfile is null
                    ? null
                    : new PrinterStatus(_printerProfile.Id, _printerProfile.Name, _printerProfile.DeviceNumber, _printer.BytesReceived, _printer.Overflowed);
            }
        }
    }

    /// <summary>Puts the printer of the profile on the bus, replacing the one already there; null takes it away. False for an unknown profile or a machine without the bus.</summary>
    public bool SetPrinter(string? profileId)
    {
        lock (Sync)
        {
            PrinterProfile? profile = profileId is null ? null : PrinterProfiles.Find(profileId);
            if (profileId is not null && profile is null) return false;
            if (profile is not null && !SupportsIecPrinter) return false;
            DetachPrinterUnsafe();
            if (profile is null) return true;
            _printerProfile = profile;
            _printer = profile.Create();
            AttachPrinterUnsafe();
            return true;
        }
    }

    /// <summary>Writes one PNG per page next to <paramref name="filePath"/> (<c>name-0001.png</c>...); empty when nothing was printed.</summary>
    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        IecPrinter? printer;
        PrinterProfile? profile;
        lock (Sync)
        {
            printer = _printer;
            profile = _printerProfile;
        }
        if (printer is null || profile is null || printer.BytesReceived == 0) return [];
        using RenderResult result = printer.Render(paper: profile.Paper);
        string full = Path.GetFullPath(filePath);
        string directory = Path.GetDirectoryName(full)!;
        string stem = Path.GetFileNameWithoutExtension(full);
        Directory.CreateDirectory(directory);
        var files = new List<string>();
        for (int index = 0; index < result.Pages.Count; index++)
        {
            string file = Path.Combine(directory, $"{stem}-{index + 1:D4}.png");
            using FileStream stream = new(file, FileMode.Create, FileAccess.Write);
            result.Pages[index].WritePng(stream);
            files.Add(file);
        }
        return files;
    }

    public void ClearPrintout()
    {
        IecPrinter? printer;
        lock (Sync) printer = _printer;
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
