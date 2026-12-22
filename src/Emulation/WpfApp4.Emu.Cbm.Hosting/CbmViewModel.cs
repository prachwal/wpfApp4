using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Emu.Cbm.Hosting;

/// <summary>
/// The shared raster machine screen plus what every 8-bit Commodore has: disk drive, Datasette and sound. Machines with a
/// cartridge slot and control ports derive from <see cref="CbmHomeViewModel"/>. Shared texts use <c>Cbm_*</c> keys; texts
/// that differ use the machine's own prefix.
/// </summary>
public abstract partial class CbmViewModel :
    RasterMachineViewModel,
    IEmulatorConfigurationController,
    IConsoleKeyHandler,
    IEmulatorCopyExpansions,
    IEmulatorPrinterController,
    IEmulatorPrinterNotifications,
    IEmulatorSerialHost
{
    private MachineConfiguration? _configuration;
    private MachineConfiguration? _activeConfiguration;
    private IRomSetCatalog? _romSets;

    public abstract ConfigurationCatalog Catalog { get; }
    public IRomSetCatalog RomSets => _romSets ??= new ProfileRomCatalog(Catalog, _session);
    public MachineConfiguration Configuration => _configuration ??= CurrentConfiguration();
    public MachineConfiguration? ActiveConfiguration => IsPoweredOn ? _activeConfiguration ??= CurrentConfiguration() : null;
    public string? ConfigurationRefusal { get; private set; }

    protected abstract MachineConfiguration CurrentConfiguration();
    protected abstract bool ApplyConfiguration(MachineConfiguration configuration);

    public bool SetConfiguration(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (Catalog.Board(configuration.BoardKey) is null) return false;
        _ = ActiveConfiguration;
        _configuration = configuration;
        OnPropertyChanged(nameof(Configuration));
        return true;
    }

    protected override bool PrepareConfiguration()
    {
        string previousProfile = _session.SelectedProfileId;
        if (!new ConfigurationValidator(Catalog).ValidateForStart(Configuration, RomSets).IsValid || !ApplyConfiguration(Configuration))
        {
            ConfigurationRefusal = Loc.Format("Configurator_Invalid", 1);
            OnPropertyChanged(nameof(ConfigurationRefusal));
            return false;
        }

        _activeConfiguration = Configuration;
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
        if (previousProfile != _session.SelectedProfileId)
        {
            _ = Settings.UpdateAsync(settings => settings with
            {
                MachineProfiles = new Dictionary<string, string>(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
                {
                    [MachineId] = _session.SelectedProfileId,
                },
            });
        }
        return true;
    }

    protected void SynchronizeConfiguration()
    {
        _configuration = _activeConfiguration = CurrentConfiguration();
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(Configuration));
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
    }

    protected override void OnProfileSelected() => SynchronizeConfiguration();

    protected override void AfterStateRestored()
    {
        SynchronizeConfiguration();
        base.AfterStateRestored();
    }

    private sealed class ProfileRomCatalog(ConfigurationCatalog catalog, CbmEmulatorSession session) : IRomSetCatalog
    {
        public IReadOnlyList<RomSetStatus> Status(string boardKey) => catalog.Board(boardKey)?.RomSetList
            .Select(set => Check(boardKey, set.Id)).OfType<RomSetStatus>().ToArray() ?? [];

        public RomSetStatus? Check(string boardKey, string romSetId)
        {
            var set = catalog.Board(boardKey)?.RomSetList.FirstOrDefault(item => item.Id == romSetId);
            var profile = catalog.Presets.FirstOrDefault(item => item.BoardKey == boardKey && item.Parameter("romSet") == romSetId);
            if (set is null || profile is null) return null;
            var missing = session.MissingRoms(profile.Id);
            var roles = set.Files.Where(file => file.Paths.Any(path =>
                missing.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))).Select(file => file.Role).ToArray();
            return new(set, missing.Count == 0, roles);
        }
    }

    private const string DiskWriteExpansionId = "disk-write";

    private readonly CbmEmulatorSession _session;
    private readonly string _prefix;
    private readonly WinMmPcmPlayer? _player;
    private bool _allowDiskWrites;
    private readonly PrintoutPreviewViewModel _printout;

    private IReadOnlyList<PrinterPanelChoice> PrinterExpansionChoices =>
        [.. PrinterProfiles.For(_session.PrinterTransport).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))];

    public override PrinterPanelViewModel? PrinterPanel { get; }

    public event EventHandler? PrinterChanged;

    protected CbmViewModel(
        CbmEmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        string machineId,
        string textPrefix,
        IEnumerable<ISerialPeripheralFactory>? serialDevices,
        IWindowFullscreenService? fullscreenService = null,
        IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(session, userSettingsService, localizationService, machineId, "Nav_" + textPrefix, "1000", fullscreenService)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        _session = session;
        _prefix = textPrefix;
        Settings = userSettingsService;
        SerialLink link = new(serialDevices ?? []);
        session.SerialSocket.Link = link;
        Serial = new SerialPortViewModel(link, localizationService, () => session.HasSerialPort);
        _printout = session.SupportsPrinter ? new PrintoutPreviewViewModel(this, localizationService, printoutFullScreenService) : PrintoutPreviewViewModel.Unavailable;
        PrinterPanel = session.SupportsPrinter
            ? new PrinterPanelViewModel(this, localizationService,
                [.. PrinterProfiles.For(session.PrinterTransport).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))],
                SetPrinterPanelSelection, "CbmPrinter", machineId,
                titleKey: session.PrinterTransport == PrinterTransport.Ieee488 ? "Emulator_PrinterIeeeTitle" : "Emulator_PrinterTitle")
            : null;
        _session.PrinterChanged += OnSessionPrinterChanged;

        // Only the running application has a sound card to feed; tests read the samples themselves.
        if (Application.Current is not null)
        {
            _player = new WinMmPcmPlayer(session.ReadAudioSamples, CbmEmulatorSession.AudioSampleRate);
            ApplyAudioSettings(userSettingsService.Current);
            userSettingsService.SettingsChanged += OnSettingsChanged;
        }
    }

    protected IUserSettingsService Settings { get; }

    /// <summary>The serial port panel; hidden on models without one.</summary>
    public SerialPortViewModel Serial { get; }

    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    protected string TextPrefix => _prefix;

    public override string InputLabel => Loc.GetString($"{_prefix}_InputLabel");

    [ObservableProperty]
    public partial string DiskStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasDisk { get; set; }

    [ObservableProperty]
    public partial string TapeStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasTape { get; set; }

    [ObservableProperty]
    public partial bool IsTapeMoving { get; set; }

    [ObservableProperty]
    public partial string NotesText { get; set; } = string.Empty;

    // The shared panel cannot know the machine's prefix, so the texts that differ are exposed here.
    public string DiskHintText => Loc.GetString($"{_prefix}_DiskHint");

    /// <summary>Whether SAVE may change the disk image file. Changing it inserts the current disk again.</summary>
    public bool AllowDiskWrites
    {
        get => _allowDiskWrites;
        set
        {
            if (!SetProperty(ref _allowDiskWrites, value))
            {
                return;
            }

            if (_session.DiskPath is { } path && !InsertDisk(path))
            {
                // Refused, so the disk stays as it was and so does the switch.
                _ = SetProperty(ref _allowDiskWrites, !value);
            }
        }
    }

    public IReadOnlyList<EmulatorExpansion> Expansions =>
    [
        .. HardwareExpansions,
        .. SupportsPrinter ? PrinterExpansionViewModel.CreateExpansions(PrinterExpansionChoices, true, _session.PrinterStatus?.ProfileId) : [],
        new EmulatorExpansion(DiskWriteExpansionId, Loc.GetString("Cbm_AllowDiskWrites"), true, AllowDiskWrites, null),
    ];

    /// <summary>The printers are devices of this copy, so the start page keeps the one that is attached.</summary>
    public IReadOnlyList<string> CopyExpansionIds =>
        SupportsPrinter ? PrinterExpansionViewModel.CopyExpansionIds(PrinterExpansionChoices) : [];

    /// <summary>True for a machine on the IEC bus; the card of the printer is shown only then.</summary>
    public bool SupportsPrinter => _session.SupportsPrinter;

    /// <summary>A choice of the printer list: an empty id is no printer.</summary>
    public sealed record PrinterChoice(string Id, string Name);

    public IReadOnlyList<PrinterChoice> PrinterChoices =>
        [new(string.Empty, Loc.GetString("Emulator_PrinterNone")), .. PrinterExpansionChoices.Select(profile => new PrinterChoice(profile.Id, profile.Name))];

    public string PrinterId
    {
        get => _session.PrinterStatus?.ProfileId ?? string.Empty;
        set
        {
            if (string.IsNullOrEmpty(value)) SetPrinter(_session.PrinterStatus?.ProfileId, false);
            else SetPrinter(value, true);
        }
    }

    public PrinterStatus? PrinterStatus => _session.PrinterStatus;

    public string PrinterStatusText => PrinterStatus is { } status
        ? Loc.Format("Emulator_PrinterStatus", status.DeviceNumber ?? 0, status.BytesReceived)
            + (status.Overflowed ? Loc.GetString("Emulator_PrinterOverflow") : string.Empty)
        : string.Empty;

    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();

    public byte[] RawPrintout() => _session.RawPrintout();

    public override PrintoutPreviewViewModel Printout => _printout;

    public void ClearPrintout()
    {
        _session.ClearPrintout();
        OnPropertyChanged(nameof(PrinterStatusText));
        PrinterPanel?.Refresh();
    }

    private bool SetPrinter(string? profileId, bool attached)
    {
        if (profileId is null || PrinterProfiles.Find(profileId) is not { } profile) return false;
        bool success = attached
            ? _session.SetPrinter(profile.Id)
            : _session.PrinterStatus?.ProfileId != profile.Id || _session.SetPrinter(null);
        OnPropertyChanged(nameof(PrinterId));
        OnPropertyChanged(nameof(PrinterStatusText));
        OnPropertyChanged(nameof(Expansions));
        return success;
    }

    private bool SetPrinterPanelSelection(string? profileId)
    {
        bool success = string.IsNullOrEmpty(profileId)
            ? _session.PrinterStatus is null || _session.SetPrinter(null)
            : SetPrinter(profileId, true);
        OnPropertyChanged(nameof(PrinterId));
        OnPropertyChanged(nameof(PrinterStatusText));
        OnPropertyChanged(nameof(Expansions));
        return success;
    }

    private void OnSessionPrinterChanged(object? sender, EventArgs e) => PrinterChanged?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void SavePrintoutAs() => PrinterPanel?.SavePrintoutAsCommand.Execute(null);

    [RelayCommand]
    private void NewSheet() => PrinterPanel?.NewSheetCommand.Execute(null);

    /// <summary>Removable hardware of the machine, besides the permission to write disks.</summary>
    protected virtual IEnumerable<EmulatorExpansion> HardwareExpansions => [];

    /// <summary>
    /// Host keys a Commodore has and a terminal does not: F1-F8 (Shift gives the even one), Home, Delete, Tab held as CTRL
    /// and Page Down held as C=. Chords with the host's Ctrl or Alt stay application shortcuts, and Shift+Tab leaves the screen.
    /// </summary>
    public virtual bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
        {
            return false;
        }

        bool shift = (modifiers & ModifierKeys.Shift) != 0;
        if (HeldModifier(key) is { } held)
        {
            if (shift && key == Key.Tab)
            {
                return false;
            }

            _session.SetModifier(held, true);
            return true;
        }

        if (key is >= Key.F1 and <= Key.F8)
        {
            int number = key - Key.F1 + 1;
            _ = SendText($"{{F{(shift && number % 2 == 1 ? number + 1 : number)}}}");
            return true;
        }

        if (key is Key.Home or Key.Delete)
        {
            _ = SendText(key == Key.Delete ? "{DEL}" : shift ? "{CLR}" : "{HOME}");
            return true;
        }

        return key == Key.PageUp && PressRestoreKey();
    }

    public void HandleKeyUp(Key key)
    {
        if (HeldModifier(key) is { } held)
        {
            _session.SetModifier(held, false);
        }
    }

    public void ReleaseKeys()
    {
        _session.SetModifier(CbmModifier.Control, false);
        _session.SetModifier(CbmModifier.Commodore, false);
    }

    /// <summary>Presses RESTORE. False on machines without that key.</summary>
    protected virtual bool PressRestoreKey() => false;

    private static CbmModifier? HeldModifier(Key key) => key switch
    {
        Key.Tab => CbmModifier.Control,
        Key.PageDown => CbmModifier.Commodore,
        _ => null,
    };

    public bool SetExpansionAttached(string id, bool attached)
    {
        if (PrinterExpansionViewModel.IsPrinterExpansion(id))
            return PrinterExpansionViewModel.SetAttached(id, attached, SetPrinter);

        if (!string.Equals(id, DiskWriteExpansionId, StringComparison.OrdinalIgnoreCase))
        {
            return SetHardwareAttached(id, attached);
        }

        AllowDiskWrites = attached;
        return true;
    }

    protected virtual bool SetHardwareAttached(string id, bool attached) => false;

    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        if (driveIndex != 0 || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        return RunMedia(filePath, "Cbm_DiskInsertedFormat", () => _session.InsertDisk(filePath, AllowDiskWrites));
    }

    public override bool EjectDisk(int driveIndex = 0) =>
        driveIndex == 0 && _session.DiskPath is { } path && RunMedia(path, null, _session.EjectDisk);

    /// <summary>An existing TAP is inserted write protected; a new file name makes a blank, writable tape.</summary>
    public override bool LoadTape(string filePath) =>
        !string.IsNullOrWhiteSpace(filePath)
        && RunMedia(filePath, "Cbm_TapeInsertedFormat", () => _session.InsertTape(filePath, writable: !File.Exists(filePath)));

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
            StatusMessage = Loc.GetString("Cbm_TapeProtected");
            return false;
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(_session.TapePath ?? string.Empty);
            return false;
        }
        finally
        {
            OnMachineTick();
        }
    }

    public override bool PowerOff()
    {
        // Switching off ends a recording, so it reaches the file now rather than waiting in memory.
        _ = TapeControl("stop");
        return base.PowerOff();
    }

    public override bool StartWavRecording(string filePath)
    {
        if (!IsPoweredOn || !_session.HasMachine || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            _session.StartWavRecording(filePath);
            OnMachineTick();
            return true;
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(filePath);
            return false;
        }
    }

    public override string? StopWavRecording()
    {
        string? path = _session.StopWavRecording();
        OnMachineTick();
        return path;
    }

    public override EmulatorRuntimeStatus GetStatus()
    {
        CbmTapeStatus tape = _session.ReadTapeStatus();
        return base.GetStatus() with
        {
            MountedDiskPath = _session.DiskPath,
            MountedTapePath = tape.Name is null ? null : _session.TapePath,
            TapeState = tape.Name is null ? null : DescribeTape(tape),
        };
    }

    /// <summary>Call at the end of the derived constructor.</summary>
    protected void CompleteSetup()
    {
        if (!_session.HasMachine)
        {
            StatusMessage = DescribeUnavailableProfile(_session.SelectedProfileId);
        }

        OnMachineTick();
    }

    protected override string DescribeUnavailableProfile(string profileId) =>
        Loc.Format($"{_prefix}_RomMissingFormat", string.Join(", ", _session.MissingRoms(profileId)));

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e?.PropertyName == nameof(IsRunning))
        {
            UpdatePlayer();
        }
    }

    protected override void OnScreenChanged() => UpdatePlayer();

    private void UpdatePlayer()
    {
        if (_player is null)
        {
            return;
        }

        bool audible = IsRunning && IsOnScreen;
        if (audible)
        {
            _player.Start();
        }

        _player.SetPaused(!audible);
    }

    protected virtual string DiskFilterKey => "Cbm_DiskFilter";

    /// <summary>Lines of the note under the panel that are specific to the machine.</summary>
    protected virtual IEnumerable<string> MachineNotes => [];

    protected override void OnMachineTick()
    {
        // The base class can call this before the constructor above has finished.
        if (_session is null)
        {
            return;
        }

        Serial?.Refresh();
        IsRecordingWav = _session.IsRecordingWav;
        OnPropertyChanged(nameof(DiskHintText));
        HasDisk = _session.DiskPath is not null;
        DiskStatusText = _session.DiskName is { } disk
            ? $"{disk} • {(_session.DiskWritable ? "RW" : "RO")}"
            : Loc.GetString("Cbm_NoDisk");
        CbmTapeStatus tape = _session.ReadTapeStatus();
        HasTape = tape.Name is not null;
        IsTapeMoving = tape.Mode is WpfApp4.Emu.Devices.Cassette.CassetteMode.Playing
            or WpfApp4.Emu.Devices.Cassette.CassetteMode.Recording
            or WpfApp4.Emu.Devices.Cassette.CassetteMode.Rewinding;
        TapeStatusText = tape.Name is null ? Loc.GetString("Cbm_NoTape") : DescribeTape(tape);
        NotesText = string.Join(Environment.NewLine,
            [
                .. _session.HasMachine ? Array.Empty<string>() : [DescribeUnavailableProfile(_session.SelectedProfileId)],
                .. _session.PendingInputCount > 0
                    ? new[] { Loc.Format("Cbm_PastePendingFormat", _session.PendingInputCount) }
                    : [],
                .. MachineNotes,
                Loc.GetString($"{_prefix}_Limitations"),
            ]);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _session.PrinterChanged -= OnSessionPrinterChanged;
            PrinterPanel?.Dispose();
            Settings.SettingsChanged -= OnSettingsChanged;
            _player?.Dispose();
            Serial.Dispose();
        }

        base.Dispose(disposing);
    }

    private static bool IsFileFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;

    private static string DescribeTape(CbmTapeStatus tape) => string.Create(
        CultureInfo.InvariantCulture,
        $"{tape.Name} • {tape.Mode} • {tape.Position:mm\\:ss} / {tape.Length:mm\\:ss}{(tape.IsWritable ? " • RW" : " • RO")}");

    /// <summary>Runs a media operation, reporting success or a file failure in the status line.</summary>
    protected bool RunMedia(string filePath, string? successKey, Action action)
    {
        try
        {
            action();
            if (successKey is not null)
            {
                StatusMessage = Loc.Format(successKey, Path.GetFileName(filePath));
            }

            OnMachineTick();
            Present();
            return true;
        }
        catch (MediaInUseException)
        {
            StatusMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(filePath));
            OnMachineTick();
            return false;
        }
        catch (Exception ex) when (IsFileFailure(ex) || ex is InvalidOperationException)
        {
            ReportFileError(filePath);
            OnMachineTick();
            return false;
        }
    }

    private void OnSettingsChanged(object? sender, UserSettings settings) => ApplyAudioSettings(settings);

    private void ApplyAudioSettings(UserSettings settings) =>
        _player?.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    protected OpenFileDialog? AskForFile(string filterKey, bool multiselect = false)
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString(filterKey), Multiselect = multiselect };
        return FileDialogs.Show(dialog) ? dialog : null;
    }

    [RelayCommand]
    private void InsertDiskFile()
    {
        if (AskForFile(DiskFilterKey) is { } dialog)
        {
            _ = InsertDisk(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectDiskFile() => _ = EjectDisk();

    [RelayCommand]
    private void InsertTapeFile()
    {
        if (AskForFile("Cbm_TapeFilter") is { } dialog)
        {
            _ = LoadTape(dialog.FileName);
        }
    }

    [RelayCommand]
    private void NewTape()
    {
        SaveFileDialog dialog = new() { Filter = Loc.GetString("Cbm_TapeFilter"), OverwritePrompt = false, FileName = $"{MachineId}-tape.tap" };
        if (!FileDialogs.Show(dialog))
        {
            return;
        }

        if (File.Exists(dialog.FileName))
        {
            StatusMessage = Loc.GetString("Cbm_TapeExists");
            return;
        }

        _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void Tape(string action) => _ = TapeControl(action);

    protected override (string Title, string FileName, string InitialDirectory, string Filter)? DescribeWavDialog() =>
        (string.Empty, $"{MachineId}.wav", string.Empty, "WAV (*.wav)|*.wav");
}
