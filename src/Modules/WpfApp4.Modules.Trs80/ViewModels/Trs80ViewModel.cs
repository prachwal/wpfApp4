using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Machines.Trs80;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Modules.Trs80.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>TRS-80 Model I screen: the shared raster machine screen plus cassette, disk and memory.</summary>
public sealed partial class Trs80ViewModel : RasterMachineViewModel, IEmulatorExpansionController, IEmulatorCopyExpansions, IEmulatorPrinterController, IEmulatorPrinterNotifications, IEmulatorConfigurationController, IEmulatorPortsController
{
    public const string InterfaceExpansionId = "expansion-interface";

    private const string RamSettingKey = "trs80.ram";
    private const string InterfaceSettingKey = "trs80.ei";
    private const string DrivesSettingKey = "trs80.drives";

    private readonly Trs80EmulatorSession _session;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly PrintoutPreviewViewModel _printout;
    private string? _tapePath;
    private readonly string?[] _diskPaths = new string?[Trs80ExpansionInterface.DriveCount];
    private MachineConfiguration? _configuration;
    private MachineConfiguration? _active;

    public ConfigurationCatalog Catalog => Trs80Configurations.Catalog;
    public IRomSetCatalog RomSets => new ProfileRomSetCatalog(Catalog, id =>
        Trs80Profile.FindById(id) is { NeedsLevel2Rom: true } && !_session.HasLevel2Rom ? [Trs80EmulatorSession.Level2RomFile] : []);
    public MachineConfiguration Configuration => _configuration ??= CurrentConfiguration();
    public MachineConfiguration? ActiveConfiguration => IsPoweredOn ? _active ??= CurrentConfiguration() : null;
    public string? ConfigurationRefusal { get; private set; }

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "5-pin DIN 500 baud Tape Interface"),
        new("video", "Video", MachinePortKind.Video, MachinePortGroup.CoreAv, "5-pin DIN Composite Monochrome CRT")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion Interface", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "40-pin Card Edge (FDC / RS-232 / Centronics / RAM)", IsAvailable: _session.HasExpansionInterface)
    ];

    private MachineConfiguration CurrentConfiguration() =>
        Trs80Configurations.For(_session.SelectedProfile, _session.RamKb, _session.HasExpansionInterface);

    public bool SetConfiguration(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.BoardKey != "trs80-model-1") return false;
        _ = ActiveConfiguration;
        _configuration = configuration;
        OnPropertyChanged(nameof(Configuration));
        return true;
    }

    protected override bool PrepareConfiguration()
    {
        var configuration = Configuration;
        string previousProfile = _session.SelectedProfileId;
        int previousRam = _session.RamKb;
        bool previousExpansion = _session.HasExpansionInterface;
        var profile = Trs80Profile.All.FirstOrDefault(item => (item.NeedsLevel2Rom ? "level2" : "demo") == configuration.Parameter("romSet", "level2"));
        bool expansion = configuration.Parameter("expansion", "on") == "on";
        if (profile is null || configuration.NumberParameter(MachineConfiguration.RamParameter) is not { } ram
            || (configuration.NumberParameter(MachineConfiguration.ClockParameter) is { } clock && clock != Trs80Machine.ClockHz)
            || !new ConfigurationValidator(Catalog).ValidateForStart(configuration, RomSets).IsValid
            || !_session.Configure(profile.Id, (int)ram, expansion))
        {
            ConfigurationRefusal = Loc.Format("Configurator_Invalid", 1);
            OnPropertyChanged(nameof(ConfigurationRefusal));
            return false;
        }
        _active = configuration;
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
        if (previousProfile != profile.Id || previousRam != ram || previousExpansion != expansion)
        {
            Persist(MachineId, profile.Id);
            Persist(RamSettingKey, ram.ToString(CultureInfo.InvariantCulture));
            Persist(InterfaceSettingKey, expansion ? "1" : "0");
        }
        return true;
    }

    protected override void OnProfileSelected() => SyncConfiguration();

    protected override void AfterStateRestored()
    {
        SyncConfiguration();
        base.AfterStateRestored();
    }

    private void SyncConfiguration()
    {
        _configuration = _active = CurrentConfiguration();
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(Configuration));
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
    }

    private static IReadOnlyList<PrinterPanelChoice> PrinterExpansionChoices =>
        [.. PrinterProfiles.For(PrinterTransport.Centronics).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))];

    public override PrinterPanelViewModel? PrinterPanel { get; }

    public event EventHandler? PrinterChanged;

    public IReadOnlyList<string> CopyExpansionIds => PrinterExpansionViewModel.CopyExpansionIds(PrinterExpansionChoices);

    public Trs80ViewModel(Trs80EmulatorSession session, IUserSettingsService userSettingsService, ILocalizationService localizationService,
        IWindowFullscreenService? fullscreenService = null, IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(session, userSettingsService, localizationService, "trs80", "Nav_Trs80", "4000", fullscreenService)
    {
        _session = session;
        _settings = userSettingsService;
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, _session.AudioSampleRate, "TRS-80-Audio");
        _printout = new PrintoutPreviewViewModel(this, localizationService, printoutFullScreenService);
        PrinterPanel = new PrinterPanelViewModel(this, localizationService, PrinterExpansionChoices,
            SetPrinterPanelSelection, "Trs80Printer", "Trs80", titleKey: "Emulator_PrinterCentronicsTitle");
        _session.PrinterChanged += OnSessionPrinterChanged;
        _settings.SettingsChanged += OnUserSettingsChanged;
        DriveSlots = [.. Enumerable.Range(0, Trs80ExpansionInterface.DriveCount).Select(number => new Trs80DriveSlot(this, number))];
        RestoreHardware(session, userSettingsService.Current.MachineProfiles);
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
        SyncAudioFromSettings(_settings.Current);
    }

    public override void OnNavigatedTo()
    {
        SyncAudioFromSettings(_settings.Current);
        base.OnNavigatedTo();
    }

    public override string StateFileExtension => ".trsstate";

    public override string InputLabel => Loc.GetString("Trs80_InputLabel");

    public override string DebuggerButtonText => Loc.GetString("Debugger_DebugZ80");

    [ObservableProperty]
    public partial string TapeStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RomNotesText { get; set; } = string.Empty;

    public IReadOnlyList<int> AvailableRamSizes => _session.AvailableRamSizes;

    public IReadOnlyList<Trs80DriveSlot> DriveSlots { get; }

    /// <summary>The Expansion Interface itself; changing it turns the machine off and on.</summary>
    public bool HasExpansionInterface
    {
        get => _session.HasExpansionInterface;
        set => _ = SetInterface(value);
    }

    public int SelectedRamKb
    {
        get => _session.RamKb;
        set => _ = SetRam(value);
    }

    public IReadOnlyList<EmulatorExpansion> Expansions
    {
        get
        {
            bool hasInterface = _session.HasExpansionInterface;
            string needsInterface = Loc.GetString("Trs80_NeedsInterface");
            int defaultRam = DefaultRamKb;
            List<EmulatorExpansion> expansions =
            [
                new(InterfaceExpansionId, Loc.GetString("Trs80_InterfaceLabel"), true, hasInterface, null),
                .. Trs80Machine.RamSizesKb.Where(kb => kb != Trs80Machine.DefaultRamKb).Select(kb =>
                {
                    bool available = _session.AvailableRamSizes.Contains(kb);
                    return new EmulatorExpansion(
                        $"ram{kb}", Loc.Format("Trs80_RamExpansionFormat", kb), available,
                        _session.RamKb == kb && (kb != defaultRam || !hasInterface), available ? null : needsInterface);
                }),
            ];
            foreach (Trs80DriveSlot slot in DriveSlots)
            {
                Trs80DiskStatus status = ReadSlot(slot.Number);
                string name = status.Name is null ? slot.Title : $"{slot.Title}: {status.Name}";
                expansions.Add(new($"drive-{slot.Number}", name, hasInterface, status.IsConnected, hasInterface ? null : needsInterface));
            }

            foreach (Trs80DriveSlot slot in DriveSlots)
            {
                Trs80DiskStatus status = ReadSlot(slot.Number);
                expansions.Add(new(
                    $"drive-{slot.Number}-write", $"{slot.Title}: {Loc.GetString("Trs80_DiskWritableLabel")}", status.Name is not null,
                    status.IsWritable, status.Name is null ? Loc.GetString("Trs80_NoDisk") : null));
            }

            expansions.AddRange(PrinterExpansionViewModel.CreateExpansions(
                PrinterExpansionChoices, hasInterface, PrinterStatus?.ProfileId,
                Loc.GetString("Trs80_NeedsInterface")));
            return expansions;
        }
    }

    /// <summary>
    /// The interface, a memory size or a drive (these turn the machine off and on), or the write enable of a disk
    /// (no restart).
    /// </summary>
    public bool SetExpansionAttached(string id, bool attached)
    {
        if (PrinterExpansionViewModel.IsPrinterExpansion(id))
        {
            return PrinterExpansionViewModel.SetAttached(id, attached, SetPrinter);
        }

        if (string.Equals(id, InterfaceExpansionId, StringComparison.OrdinalIgnoreCase))
        {
            return SetInterface(attached);
        }

        for (int drive = 0; drive < Trs80ExpansionInterface.DriveCount; drive++)
        {
            if (string.Equals(id, $"drive-{drive}", StringComparison.OrdinalIgnoreCase))
            {
                return SetDriveConnected(drive, attached);
            }

            if (string.Equals(id, $"drive-{drive}-write", StringComparison.OrdinalIgnoreCase))
            {
                return SetDiskWritable(drive, attached);
            }
        }

        int ramKb = Trs80Machine.RamSizesKb.FirstOrDefault(
            kb => kb != Trs80Machine.DefaultRamKb && string.Equals($"ram{kb}", id, StringComparison.OrdinalIgnoreCase));
        if (ramKb == 0)
        {
            return false;
        }

        // Taking out a memory size that is not fitted changes nothing; otherwise the most memory returns.
        return attached ? SetRam(ramKb) : _session.RamKb != ramKb || SetRam(DefaultRamKb);
    }

    internal Trs80DiskStatus ReadSlot(int drive) => _session.ReadDiskStatus(drive);

    internal string DescribeDrive(int drive)
    {
        Trs80DiskStatus status = ReadSlot(drive);
        if (!status.IsConnected)
        {
            return Loc.GetString(_session.HasExpansionInterface ? "Trs80_NoDrive" : "Trs80_NeedsInterface");
        }

        return status.Name is null ? Loc.GetString("Trs80_NoDisk") : $"{status.Name} • {(status.IsWritable ? "RW" : "RO")}";
    }

    internal void ChooseDisk(int drive)
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Trs80_DiskFilter") };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertDisk(dialog.FileName, drive);
        }
    }

    internal bool SetDriveConnected(int drive, bool connected)
    {
        if (!_session.HasExpansionInterface)
        {
            StatusMessage = Loc.GetString("Trs80_NeedsInterface");
            return false;
        }

        if (ReadSlot(drive).IsConnected == connected)
        {
            return true;
        }

        if (!_session.SetDriveConnected(drive, connected))
        {
            return false;
        }

        if (!connected)
        {
            _diskPaths[drive] = null;
        }

        Persist(DrivesSettingKey, string.Join(',', Enumerable.Range(0, Trs80ExpansionInterface.DriveCount).Where(d => ReadSlot(d).IsConnected)));
        StatusMessage = string.Empty;
        AfterMachineReplaced();
        return true;
    }

    internal bool SetDiskWritable(int drive, bool writable)
    {
        bool done;
        try
        {
            done = _session.SetDiskWritable(drive, writable);
        }
        catch (MediaInUseException)
        {
            StatusMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(_diskPaths[drive] ?? string.Empty));
            OnMachineTick();
            return false;
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(_diskPaths[drive] ?? string.Empty);
            done = false;
        }

        if (!done)
        {
            StatusMessage = Loc.GetString("Trs80_DiskCannotBeWritten");
        }

        OnMachineTick();
        return done;
    }

    public override EmulatorRuntimeStatus GetStatus()
    {
        Trs80TapeStatus tape = _session.ReadTapeStatus();
        return base.GetStatus() with
        {
            // The status has room for one path: drive 0. The other drives show their disks in the expansion names.
            MountedDiskPath = ReadSlot(0).Name is null ? null : _diskPaths[0],
            MountedTapePath = tape.Name is null ? null : _tapePath,
            TapeState = tape.Name is null ? null : DescribeTape(tape),
        };
    }

    public PrinterStatus? PrinterStatus => _session.PrinterStatus;

    public override PrintoutPreviewViewModel Printout => _printout;

    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);

    public void ClearPrintout() => _session.ClearPrintout();

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();

    public byte[] RawPrintout() => _session.RawPrintout();

    private bool SetPrinter(string profileId, bool attached)
    {
        bool success = attached
            ? _session.SetPrinter(profileId)
            : PrinterStatus?.ProfileId != profileId || _session.SetPrinter(null);
        NotifyPrinterProperties();
        return success;
    }

    private bool SetPrinterPanelSelection(string? profileId)
    {
        bool success = string.IsNullOrEmpty(profileId)
            ? PrinterStatus is null || _session.SetPrinter(null)
            : _session.SetPrinter(profileId);
        NotifyPrinterProperties();
        return success;
    }

    private void NotifyPrinterProperties()
    {
        OnPropertyChanged(nameof(PrinterStatus));
        OnPropertyChanged(nameof(Expansions));
        PrinterPanel?.Refresh();
    }

    private void OnSessionPrinterChanged(object? sender, EventArgs e)
    {
        PrinterChanged?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(nameof(Expansions));
    }

    public override bool PowerOff()
    {
        // Switching off ends a recording, so it reaches the file now rather than waiting in memory.
        _ = TapeControl("stop");
        return base.PowerOff();
    }

    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        if (driveIndex is < 0 or >= Trs80ExpansionInterface.DriveCount || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        if (!ReadSlot(driveIndex).IsConnected)
        {
            StatusMessage = _session.HasExpansionInterface
                ? Loc.Format("Trs80_NoDriveFormat", driveIndex)
                : Loc.GetString("Trs80_NeedsInterface");
            return false;
        }

        try
        {
            _session.InsertDisk(filePath, driveIndex);
            _diskPaths[driveIndex] = filePath;
            StatusMessage = Loc.Format("Trs80_DiskInsertedFormat", driveIndex, Path.GetFileName(filePath));
            OnMachineTick();
            return true;
        }
        catch (MediaInUseException)
        {
            StatusMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(filePath));
            return false;
        }
        catch (Exception ex) when (IsFileFailure(ex) || ex is InvalidOperationException)
        {
            ReportFileError(filePath);
            return false;
        }
    }

    public override bool EjectDisk(int driveIndex = 0)
    {
        bool ejected = _session.EjectDisk(driveIndex);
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
        catch (MediaInUseException)
        {
            StatusMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(filePath));
            return false;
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

        // The size list changes with the interface; the same list object is returned otherwise.
        OnPropertyChanged(nameof(AvailableRamSizes));
        OnPropertyChanged(nameof(SelectedRamKb));
        OnPropertyChanged(nameof(HasExpansionInterface));
        OnPropertyChanged(nameof(PrinterStatus));
        OnPropertyChanged(nameof(Expansions));
        PrinterPanel?.Refresh();
        foreach (Trs80DriveSlot slot in DriveSlots)
        {
            slot.Refresh();
        }
        Trs80TapeStatus tape = _session.ReadTapeStatus();
        TapeStatusText = tape.Name is null ? Loc.GetString("Trs80_NoTape") : DescribeTape(tape);
        RomNotesText = string.Join(Environment.NewLine,
            Loc.GetString(_session.HasLevel2Rom ? "Trs80_RomPresent" : "Trs80_RomMissing"),
            Loc.GetString(_session.HasCharacterRom ? "Trs80_FontRom" : "Trs80_FontFallback"));
    }

    protected override void Dispose(bool disposing)
    {
        // Closing the application must not lose a recording.
        if (disposing)
        {
            _session.PrinterChanged -= OnSessionPrinterChanged;
            PrinterPanel?.Dispose();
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

    protected override void StartAudio() => _audioPlayer.Start();

    protected override void StopAudio() => _audioPlayer.Stop();

    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    protected override void OnDisposing()
    {
        _session.SetAudioEnabled(false);
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnUserSettingsChanged;
        base.OnDisposing();
    }

    private void OnUserSettingsChanged(object? sender, UserSettings settings) => SyncAudioFromSettings(settings);

    private void SyncAudioFromSettings(UserSettings settings)
    {
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted,
            settings.AudioOutputChannelMode, settings.AudioOutputSampleRate, settings.AudioOutputBufferMs);
        _session.SetAudioEnabled(!settings.AudioMuted && settings.AudioVolumePercent > 0);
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

        Persist(RamSettingKey, ramKb.ToString(CultureInfo.InvariantCulture));
        SyncConfiguration();
        StatusMessage = string.Empty;
        AfterMachineReplaced();
        return true;
    }

    private int DefaultRamKb =>
        _session.HasExpansionInterface ? Trs80Machine.DefaultRamKb : Trs80Machine.MaximumRamWithoutInterfaceKb;

    private static void RestoreHardware(Trs80EmulatorSession session, Dictionary<string, string> saved)
    {
        if (saved.TryGetValue(DrivesSettingKey, out string? drives))
        {
            string[] fitted = drives.Split(',', StringSplitOptions.RemoveEmptyEntries);
            for (int drive = 0; drive < Trs80ExpansionInterface.DriveCount; drive++)
            {
                _ = session.SetDriveConnected(drive, fitted.Contains(drive.ToString(CultureInfo.InvariantCulture)));
            }
        }

        if (saved.TryGetValue(InterfaceSettingKey, out string? hasInterface) && hasInterface == "0")
        {
            _ = session.SetExpansionInterface(false);
        }
    }

    private bool SetInterface(bool present)
    {
        if (present == _session.HasExpansionInterface)
        {
            return true;
        }

        if (!_session.SetExpansionInterface(present))
        {
            return false;
        }

        Persist(InterfaceSettingKey, present ? "1" : "0");
        Persist(RamSettingKey, _session.RamKb.ToString(CultureInfo.InvariantCulture));
        SyncConfiguration();
        StatusMessage = string.Empty;
        AfterMachineReplaced();
        return true;
    }

    private void Persist(string key, string value) => _ = _settings.UpdateAsync(settings => settings with
    {
        MachineProfiles = new Dictionary<string, string>(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
        {
            [key] = value,
        },
    });

    [RelayCommand]
    private void InsertTapeFile()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Trs80_TapeFilter") };
        if (FileDialogs.Show(dialog))
        {
            _ = LoadTape(dialog.FileName);
        }
    }

    [RelayCommand]
    private void NewTape()
    {
        SaveFileDialog dialog = new() { Filter = Loc.GetString("Trs80_TapeFilter"), OverwritePrompt = false, FileName = "trs80-tape.wav" };
        if (!FileDialogs.Show(dialog))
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
