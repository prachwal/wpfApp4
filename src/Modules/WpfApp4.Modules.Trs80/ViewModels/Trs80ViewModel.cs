using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Machines.Trs80;
using WpfApp4.Modules.Trs80.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>TRS-80 Model I screen: the shared raster machine screen plus cassette, disk and memory.</summary>
public sealed partial class Trs80ViewModel : RasterMachineViewModel, IEmulatorExpansionController
{
    /// <summary>Expansion id that stands for the removed write protect tab of the disk.</summary>
    public const string DiskWriteExpansionId = "disk-a-write";

    private const string RamSettingKey = "trs80.ram";

    private readonly Trs80EmulatorSession _session;
    private readonly IUserSettingsService _settings;
    private string? _tapePath;
    private string? _diskPath;

    public Trs80ViewModel(Trs80EmulatorSession session, IUserSettingsService userSettingsService, ILocalizationService localizationService)
        : base(session, userSettingsService, localizationService, "trs80", "Nav_Trs80", "4000")
    {
        _session = session;
        _settings = userSettingsService;
        if (userSettingsService.Current.MachineProfiles.TryGetValue(RamSettingKey, out string? saved)
            && int.TryParse(saved, NumberStyles.None, CultureInfo.InvariantCulture, out int ramKb))
        {
            _ = session.SetRamKb(ramKb);
        }

        if (!session.HasLevel2Rom)
        {
            StatusMessage = Loc.GetString("Trs80_RomMissing");
        }

        OnMachineTick();
    }

    public override string StateFileExtension => ".trsstate";

    public override string InputLabel => Loc.GetString("Trs80_InputLabel");

    public override string DebuggerButtonText => Loc.GetString("Debugger_DebugZ80");

    [ObservableProperty]
    public partial string TapeStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DiskStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RomNotesText { get; set; } = string.Empty;

    public IReadOnlyList<int> AvailableRamSizes { get; } = Trs80Machine.RamSizesKb;

    public int SelectedRamKb
    {
        get => _session.RamKb;
        set => _ = SetRam(value);
    }

    public bool IsDiskWritable
    {
        get => _session.ReadDiskStatus().IsWritable;
        set => _ = SetDiskWritable(value);
    }

    public IReadOnlyList<EmulatorExpansion> Expansions =>
    [
        .. Trs80Machine.RamSizesKb.Where(kb => kb != Trs80Machine.DefaultRamKb).Select(kb => new EmulatorExpansion(
            $"ram{kb}", Loc.Format("Trs80_RamExpansionFormat", kb), true, _session.RamKb == kb, null)),
        new EmulatorExpansion(
            DiskWriteExpansionId, Loc.GetString("Trs80_DiskWritableLabel"), _session.ReadDiskStatus().Name is not null,
            _session.ReadDiskStatus().IsWritable, null),
    ];

    /// <summary>A memory size (turns the machine off and on) or the disk write enable (no restart).</summary>
    public bool SetExpansionAttached(string id, bool attached)
    {
        if (string.Equals(id, DiskWriteExpansionId, StringComparison.OrdinalIgnoreCase))
        {
            return SetDiskWritable(attached);
        }

        int ramKb = Trs80Machine.RamSizesKb.FirstOrDefault(
            kb => kb != Trs80Machine.DefaultRamKb && string.Equals($"ram{kb}", id, StringComparison.OrdinalIgnoreCase));
        if (ramKb == 0)
        {
            return false;
        }

        // Taking out a memory size that is not fitted changes nothing; otherwise the default 48 KB returns.
        return attached ? SetRam(ramKb) : _session.RamKb != ramKb || SetRam(Trs80Machine.DefaultRamKb);
    }

    public override EmulatorRuntimeStatus GetStatus()
    {
        Trs80TapeStatus tape = _session.ReadTapeStatus();
        return base.GetStatus() with
        {
            MountedDiskPath = _session.ReadDiskStatus().Name is null ? null : _diskPath,
            MountedTapePath = tape.Name is null ? null : _tapePath,
            TapeState = tape.Name is null ? null : DescribeTape(tape),
        };
    }

    public override bool PowerOff()
    {
        // Switching off ends a recording, so it reaches the file now rather than waiting in memory.
        _ = TapeControl("stop");
        return base.PowerOff();
    }

    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        if (driveIndex != 0 || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            _session.InsertDisk(filePath);
            _diskPath = filePath;
            StatusMessage = Loc.Format("Trs80_DiskInsertedFormat", Path.GetFileName(filePath));
            OnMachineTick();
            return true;
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(filePath);
            return false;
        }
    }

    public override bool EjectDisk(int driveIndex = 0)
    {
        bool ejected = driveIndex == 0 && _session.EjectDisk();
        OnMachineTick();
        return ejected;
    }

    /// <summary>An existing WAV is inserted write protected; a new file name makes a blank, writable tape.</summary>
    public override bool LoadTape(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            _session.InsertTape(filePath, writable: !File.Exists(filePath));
            _tapePath = filePath;
            StatusMessage = Loc.Format("Trs80_TapeInsertedFormat", Path.GetFileName(filePath));
            OnMachineTick();
            return true;
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(filePath);
            return false;
        }
    }

    public override bool TapeControl(string action)
    {
        if (!IsPoweredOn)
        {
            return false;
        }

        try
        {
            return _session.ControlTape(action);
        }
        catch (InvalidOperationException)
        {
            StatusMessage = Loc.GetString("Trs80_TapeProtected");
            return false;
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(_tapePath ?? string.Empty);
            return false;
        }
        finally
        {
            OnMachineTick();
        }
    }

    protected override string DescribeUnavailableProfile(string profileId) => Loc.GetString("Trs80_RomMissing");

    protected override void OnMachineTick()
    {
        // The base class can call this before the constructor above has finished.
        if (_session is null)
        {
            return;
        }

        OnPropertyChanged(nameof(SelectedRamKb));
        OnPropertyChanged(nameof(IsDiskWritable));
        Trs80TapeStatus tape = _session.ReadTapeStatus();
        TapeStatusText = tape.Name is null ? Loc.GetString("Trs80_NoTape") : DescribeTape(tape);
        Trs80DiskStatus disk = _session.ReadDiskStatus();
        DiskStatusText = disk.Name is null ? Loc.GetString("Trs80_NoDisk") : $"{disk.Name} • {(disk.IsWritable ? "RW" : "RO")}";
        RomNotesText = string.Join(Environment.NewLine,
            Loc.GetString(_session.HasLevel2Rom ? "Trs80_RomPresent" : "Trs80_RomMissing"),
            Loc.GetString(_session.HasCharacterRom ? "Trs80_FontRom" : "Trs80_FontFallback"));
    }

    protected override void Dispose(bool disposing)
    {
        // Closing the application must not lose a recording.
        if (disposing)
        {
            try
            {
                _ = _session.ControlTape("stop");
            }
            catch (Exception ex) when (IsFileFailure(ex))
            {
                // Nothing more can be done while the application closes.
            }
        }

        base.Dispose(disposing);
    }

    private static bool IsFileFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;

    private static string DescribeTape(Trs80TapeStatus tape) => string.Create(
        CultureInfo.InvariantCulture,
        $"{tape.Name} • {tape.Mode} • {tape.Position:mm\\:ss} / {tape.Length:mm\\:ss}{(tape.IsWritable ? " • RW" : " • RO")}");

    private bool SetRam(int ramKb)
    {
        if (ramKb == _session.RamKb)
        {
            return true;
        }

        if (!_session.SetRamKb(ramKb))
        {
            return false;
        }

        _ = _settings.UpdateAsync(settings => settings with
        {
            MachineProfiles = new Dictionary<string, string>(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [RamSettingKey] = ramKb.ToString(CultureInfo.InvariantCulture),
            },
        });
        StatusMessage = string.Empty;
        AfterMachineReplaced();
        return true;
    }

    private bool SetDiskWritable(bool writable)
    {
        bool done;
        try
        {
            done = _session.SetDiskWritable(writable);
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(_diskPath ?? string.Empty);
            done = false;
        }

        if (!done)
        {
            StatusMessage = Loc.GetString("Trs80_DiskCannotBeWritten");
        }

        OnMachineTick();
        return done;
    }

    [RelayCommand]
    private void InsertDiskFile()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Trs80_DiskFilter") };
        if (dialog.ShowDialog() == true)
        {
            _ = InsertDisk(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectDiskFile() => _ = EjectDisk();

    [RelayCommand]
    private void InsertTapeFile()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Trs80_TapeFilter") };
        if (dialog.ShowDialog() == true)
        {
            _ = LoadTape(dialog.FileName);
        }
    }

    [RelayCommand]
    private void NewTape()
    {
        SaveFileDialog dialog = new() { Filter = Loc.GetString("Trs80_TapeFilter"), OverwritePrompt = false, FileName = "trs80-tape.wav" };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (File.Exists(dialog.FileName))
        {
            StatusMessage = Loc.GetString("Trs80_TapeExists");
            return;
        }

        _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void Tape(string action) => _ = TapeControl(action);

    [RelayCommand]
    private void PressBreak() => _ = SendText("\u001B");

    [RelayCommand]
    private void PressClear() => _ = SendText("\f");
}
