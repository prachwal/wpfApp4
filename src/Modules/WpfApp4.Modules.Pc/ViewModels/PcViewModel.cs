using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Modules.Pc;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>IBM PC/XT screen: the shared raster machine screen plus profile, floppy drives, XT-IDE hard disk and cards.</summary>
public sealed partial class PcViewModel : RasterMachineViewModel, IEmulatorExpansionController, IEmulatorCopyExpansions, IEmulatorHardDiskController
{
    private readonly PcEmulatorSession _session;
    private readonly ExpansionSet<PcViewModel> _expansions;
    private string? _hardDiskError;

    public PcViewModel(PcEmulatorSession session, IUserSettingsService userSettingsService, ILocalizationService localizationService)
        : base(session, userSettingsService, localizationService, PcExpansions.MachineId, "Nav_Pc", "0000")
    {
        _session = session;
        _expansions = new(this, PcExpansions.All, localizationService, () => OnPropertyChanged(nameof(Expansions)), () => Reset());
        if (!session.HasBios)
        {
            StatusMessage = Loc.Format("Pc_RomMissing", PcEmulatorSession.BiosFile);
        }

        OnMachineTick();
    }

    public override string StateFileExtension => ".pcstate";

    public override string InputLabel => Loc.GetString("Pc_InputLabel");

    public override string DebuggerButtonText => Loc.GetString("Pc_DebugButton");

    [ObservableProperty]
    public partial string FloppyAText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FloppyBText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string HardDiskText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MachineNoteText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string XtIdeNoteText { get; set; } = string.Empty;

    public string RomNoteText => Loc.Format("Pc_RomNote", PcEmulatorSession.RomFolder, PcEmulatorSession.BiosFile);

    public bool IsFloppyAWritable
    {
        get => _session.IsFloppyWritable(0);
        set => _ = SetFloppyWritable(0, value);
    }

    public bool IsFloppyBWritable
    {
        get => _session.IsFloppyWritable(1);
        set => _ = SetFloppyWritable(1, value);
    }

    public bool IsHardDiskWritable
    {
        get => _session.IsHardDiskWritable;
        set
        {
            _ = _session.SetHardDiskWritable(value);
            StatusMessage = DescribeError(_session.LastError, _session.HardDiskPath ?? string.Empty);
            OnMachineTick();
        }
    }

    /// <summary>The XT-IDE card in the expansion slot; changing it resets the machine.</summary>
    public bool HasXtIde
    {
        get => _session.HasXtIde;
        set => _ = SetExpansionAttached(CardIds.Hdc, value);
    }

    public IReadOnlyList<EmulatorExpansion> Expansions => _expansions.Expansions;

    public IReadOnlyList<string> CopyExpansionIds => _expansions.CopyExpansionIds;

    public bool SetExpansionAttached(string id, bool attached)
    {
        bool changed = _expansions.SetAttached(id, attached);
        OnMachineTick();
        return changed;
    }

    /// <summary>Called by the XT-IDE expansion; the reset that follows is done by the expansion set.</summary>
    public bool SetXtIde(bool fitted)
    {
        _session.SetXtIde(fitted);
        OnMachineTick();
        return true;
    }

    public bool IsFloppyWritable(int driveIndex) => _session.IsFloppyWritable(driveIndex);

    public bool SetFloppyWritable(int driveIndex, bool writable)
    {
        bool changed = _session.SetFloppyWritable(driveIndex, writable);
        StatusMessage = changed ? string.Empty : DescribeError(_session.LastError, _session.FloppyPath(driveIndex) ?? string.Empty);
        OnMachineTick();
        return changed;
    }

    /// <summary>Drive A: (0) or B: (1); the image is held by the drive until it is ejected.</summary>
    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool inserted = _session.InsertDisk(filePath, driveIndex);
        StatusMessage = inserted ? string.Empty : DescribeError(_session.LastError, filePath);
        OnMachineTick();
        return inserted;
    }

    public override bool EjectDisk(int driveIndex = 0)
    {
        bool ejected = _session.EjectDisk(driveIndex);
        StatusMessage = string.Empty;
        OnMachineTick();
        return ejected;
    }

    public EmulatorHardDisk? HardDisk => _session.DescribeHardDisk();

    public string? HardDiskError => _hardDiskError;

    public bool InsertHardDisk(string filePath, bool writable)
    {
        bool inserted = _session.InsertHardDisk(filePath, writable);
        _hardDiskError = inserted ? null : DescribeError(_session.LastError, filePath);
        StatusMessage = _hardDiskError ?? string.Empty;
        OnMachineTick();
        return inserted;
    }

    public bool EjectHardDisk()
    {
        _ = _session.EjectHardDisk();
        _hardDiskError = null;
        StatusMessage = string.Empty;
        OnMachineTick();
        return true;
    }

    public override EmulatorRuntimeStatus GetStatus() => base.GetStatus() with { MountedDiskPath = _session.FloppyPath(0) };

    protected override void OnMachineTick()
    {
        // The base class can call this before the constructor above has finished.
        if (_session is null)
        {
            return;
        }

        FloppyAText = FloppyLabel(0);
        FloppyBText = FloppyLabel(1);
        HardDiskText = _session.DescribeHardDisk() is { } disk
            ? disk.ImageName ?? Loc.GetString("Pc_NoDisk")
            : Loc.GetString("Pc_NoHardDisk");
        XtIdeNoteText = _session.HasXtIde && !_session.XtIdeRomAvailable ? Loc.GetString("Pc_XtIdeRomMissing") : string.Empty;
        MachineNoteText = _session.IsHalted ? Loc.GetString("Pc_Halted") : string.Empty;
        OnPropertyChanged(nameof(IsFloppyAWritable));
        OnPropertyChanged(nameof(IsFloppyBWritable));
        OnPropertyChanged(nameof(IsHardDiskWritable));
        OnPropertyChanged(nameof(HasXtIde));
        OnPropertyChanged(nameof(Expansions));
    }

    private string FloppyLabel(int driveIndex) =>
        _session.FloppyPath(driveIndex) is { } path ? Path.GetFileName(path) : Loc.GetString("Pc_NoDisk");

    // Error text for the screen: a session error is a resource key, a file error or an in-use message is shown as it is.
    private string DescribeError(string? error, string path) => error switch
    {
        PcEmulatorSession.ErrorNoMachine => Loc.Format("Pc_RomMissing", PcEmulatorSession.BiosFile),
        PcEmulatorSession.ErrorNoHardDisk => Loc.GetString("Pc_Error_NoHardDisk"),
        PcEmulatorSession.ErrorReadOnlyFile => Loc.GetString("Pc_Error_ReadOnlyFile"),
        _ => MediaInUseException.Describe(error, path, Loc),
    };

    [RelayCommand]
    private void InsertFloppyA() => PickFile(path => InsertDisk(path, 0));

    [RelayCommand]
    private void EjectFloppyA() => _ = EjectDisk(0);

    [RelayCommand]
    private void InsertFloppyB() => PickFile(path => InsertDisk(path, 1));

    [RelayCommand]
    private void EjectFloppyB() => _ = EjectDisk(1);

    [RelayCommand]
    private void PickHardDisk() => PickFile(path => InsertHardDisk(path, IsHardDiskWritable));

    [RelayCommand]
    private void EjectHardDiskImage() => _ = EjectHardDisk();

    private void PickFile(Action<string> insert)
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Pc_DiskFilter") };
        if (FileDialogs.Show(dialog))
        {
            insert(dialog.FileName);
        }
    }
}
