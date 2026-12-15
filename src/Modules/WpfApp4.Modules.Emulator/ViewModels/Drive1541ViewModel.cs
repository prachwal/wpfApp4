using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Options;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Emulator;

/// <summary>
/// MVVM ViewModel for the Commodore 1541 Floppy Disk Drive (Device #8) control panel.
/// </summary>
public sealed partial class Drive1541ViewModel : ObservableObject
{
    private readonly C64EmulatorSession _session;
    private readonly Action<DiskEmulationMode> _onDiskModeChanged;
    private bool _isSyncing;

    public Drive1541ViewModel(
        C64EmulatorSession session,
        ILocalizationService localizationService,
        Action<DiskEmulationMode> onDiskModeChanged)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(onDiskModeChanged);

        _session = session;
        Loc = localizationService;
        _onDiskModeChanged = onDiskModeChanged;

        CanUseExact1541 = C64EmulatorSession.HasExact1541Rom();
        RefreshState();
    }

    public ILocalizationService Loc { get; }

    public bool CanUseExact1541 { get; }

    [ObservableProperty]
    public partial bool HasDisk { get; set; }

    [ObservableProperty]
    public partial string DiskName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Activity))]
    public partial bool ActivityLedOn { get; set; }

    public DriveActivity Activity => ActivityLedOn ? DriveActivity.Read : DriveActivity.Idle;

    [ObservableProperty]
    public partial bool IsExact1541Mode { get; set; }

    [ObservableProperty]
    public partial string DriveStatusText { get; set; } = "HLE • Device #8";

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    partial void OnIsExact1541ModeChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        _onDiskModeChanged(value ? DiskEmulationMode.Exact1541 : DiskEmulationMode.Hle);
        RefreshState();
    }

    public void RefreshState()
    {
        (bool hasDisk, string? name, bool active) = _session.WithDiskDrive((disk, exact) =>
        {
            if (disk is null)
            {
                return (false, (string?)null, false);
            }

            bool led = disk.Activity != DriveActivity.Idle;
            return (disk.HasDisk, disk.ImageName, led);
        });

        _isSyncing = true;
        try
        {
            IsExact1541Mode = _session.DiskMode == DiskEmulationMode.Exact1541;
        }
        finally
        {
            _isSyncing = false;
        }

        HasDisk = hasDisk;
        DiskName = hasDisk && !string.IsNullOrWhiteSpace(name) ? name : Loc.GetString("Emulator_NoDiskInserted");
        ActivityLedOn = active;
        DriveStatusText = IsExact1541Mode ? "Exact 1541 (6502 + VIA) • #8" : "HLE KERNAL • #8";
    }

    /// <summary>Puts a PRG from memory on a made-up disk in drive 8; false when the machine is off.</summary>
    public bool LoadProgram(string name, byte[] data)
    {
        ErrorMessage = null;
        if (!_session.InsertProgram(name, data))
        {
            return false;
        }

        RefreshState();
        return true;
    }

    public bool LoadDiskFromPath(string path)
    {
        try
        {
            ErrorMessage = null;
            _session.InsertDisk(path);
            RefreshState();
            return true;
        }
        catch (MediaInUseException)
        {
            ErrorMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(path));
            return false;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorMessage = ex.Message;
            return false;
        }
    }

    [RelayCommand]
    private void DropDisk(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) LoadDiskFromPath(path);
    }

    [RelayCommand]
    private void BrowseDisk()
    {
        string filter = IsExact1541Mode
            ? "C64 Disk Images (*.d64;*.g64;*.prg)|*.d64;*.g64;*.prg|All files (*.*)|*.*"
            : "C64 Disk Images (*.d64;*.prg)|*.d64;*.prg|All files (*.*)|*.*";

        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("Emulator_DriveBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("c64") ?? string.Empty,
            Filter = filter
        };

        if (FileDialogs.Show(dialog))
        {
            LoadDiskFromPath(dialog.FileName);
        }
    }

    [RelayCommand]
    private void Eject()
    {
        ErrorMessage = null;
        _session.WithDiskDrive(disk => disk.Eject());
        RefreshState();
    }

    [RelayCommand]
    private void LoadDirectory()
    {
        _session.TypeAscii("LOAD \"$\",8\r");
    }

    [RelayCommand]
    private void LoadFirstProgram()
    {
        _session.TypeAscii("LOAD \"*\",8,1\r");
    }
}
