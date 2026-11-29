using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Vic20;
using WpfApp4.Modules.Vic20.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>VIC-20 screen: the shared raster machine screen plus RAM blocks, media, cartridge, joystick and sound.</summary>
public sealed partial class Vic20ViewModel :
    RasterMachineViewModel,
    IEmulatorExpansionController,
    IEmulatorCartridgeController,
    IEmulatorJoystickController
{
    private const string RamSettingKey = "vic20.ram";
    private const string DiskWriteExpansionId = "disk-write";
    private const double StickThreshold = 0.5;

    private static readonly (string Id, Vic20RamBlocks Block, string NameKey)[] RamExpansions =
    [
        ("ram-0400", Vic20RamBlocks.At0400, "Vic20_Ram0400"),
        ("ram-2000", Vic20RamBlocks.At2000, "Vic20_Ram2000"),
        ("ram-4000", Vic20RamBlocks.At4000, "Vic20_Ram4000"),
        ("ram-a000", Vic20RamBlocks.AtA000, "Vic20_RamA000"),
    ];

    private readonly Vic20EmulatorSession _session;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer? _player;
    private bool _allowDiskWrites;

    public Vic20ViewModel(
        Vic20EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepad = null)
        : base(session, userSettingsService, localizationService, "vic20", "Nav_Vic20", "1000")
    {
        _session = session;
        _settings = userSettingsService;
        if (userSettingsService.Current.MachineProfiles.TryGetValue(RamSettingKey, out string? saved)
            && int.TryParse(saved, NumberStyles.None, CultureInfo.InvariantCulture, out int blocks)
            && blocks is >= 0 and <= 15)
        {
            _ = session.SetRamBlocks((Vic20RamBlocks)blocks);
        }

        if (gamepad is not null)
        {
            session.HostJoystick = () => ReadGamepad(gamepad.GetState(0));
        }

        // Only the running application has a sound card to feed; tests read the samples themselves.
        if (Application.Current is not null)
        {
            _player = new WinMmPcmPlayer(session.ReadAudioSamples, Vic20EmulatorSession.AudioSampleRate);
            ApplyAudioSettings(userSettingsService.Current);
            userSettingsService.SettingsChanged += OnSettingsChanged;
        }

        if (!session.HasMachine)
        {
            StatusMessage = DescribeUnavailableProfile(session.SelectedProfileId);
        }

        OnMachineTick();
    }

    public override string StateFileExtension => ".v20state";

    public override string InputLabel => Loc.GetString("Vic20_InputLabel");

    public override bool IsRecordingWav => _session.IsRecordingWav;

    [ObservableProperty]
    public partial string DiskStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TapeStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CartridgeStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NotesText { get; set; } = string.Empty;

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

            if (_session.DiskPath is { } path)
            {
                _ = InsertDisk(path);
            }
        }
    }

    public bool HasRam0400
    {
        get => _session.RamBlocks.HasFlag(Vic20RamBlocks.At0400);
        set => _ = SetRamBlock(Vic20RamBlocks.At0400, value);
    }

    public bool HasRam2000
    {
        get => _session.RamBlocks.HasFlag(Vic20RamBlocks.At2000);
        set => _ = SetRamBlock(Vic20RamBlocks.At2000, value);
    }

    public bool HasRam4000
    {
        get => _session.RamBlocks.HasFlag(Vic20RamBlocks.At4000);
        set => _ = SetRamBlock(Vic20RamBlocks.At4000, value);
    }

    public bool HasRamA000
    {
        get => _session.RamBlocks.HasFlag(Vic20RamBlocks.AtA000);
        set => _ = SetRamBlock(Vic20RamBlocks.AtA000, value);
    }

    public IReadOnlyList<EmulatorExpansion> Expansions =>
    [
        .. RamExpansions.Select(ram => new EmulatorExpansion(
            ram.Id, Loc.GetString(ram.NameKey), true, _session.RamBlocks.HasFlag(ram.Block), null)),
        new EmulatorExpansion(DiskWriteExpansionId, Loc.GetString("Vic20_AllowDiskWrites"), true, AllowDiskWrites, null),
    ];

    public IReadOnlyList<int> JoystickPorts { get; } = [1];

    public bool IsCartridgeInserted => _session.CartridgeDescription is not null;

    public bool SetExpansionAttached(string id, bool attached)
    {
        if (string.Equals(id, DiskWriteExpansionId, StringComparison.OrdinalIgnoreCase))
        {
            AllowDiskWrites = attached;
            return true;
        }

        (string Id, Vic20RamBlocks Block, string NameKey) ram =
            RamExpansions.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
        return ram.Id is not null && SetRamBlock(ram.Block, attached);
    }

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port != 1)
        {
            return false;
        }

        _session.SetJoystick(ToButtons(up, down, left, right, fire));
        return true;
    }

    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        if (driveIndex != 0 || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        return RunMedia(filePath, "Vic20_DiskInsertedFormat", () => _session.InsertDisk(filePath, AllowDiskWrites));
    }

    public override bool EjectDisk(int driveIndex = 0) =>
        driveIndex == 0 && _session.DiskPath is { } path && RunMedia(path, null, _session.EjectDisk);

    /// <summary>An existing TAP is inserted write protected; a new file name makes a blank, writable tape.</summary>
    public override bool LoadTape(string filePath) =>
        !string.IsNullOrWhiteSpace(filePath)
        && RunMedia(filePath, "Vic20_TapeInsertedFormat", () => _session.InsertTape(filePath, writable: !File.Exists(filePath)));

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
            StatusMessage = Loc.GetString("Vic20_TapeProtected");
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

    public bool InsertCartridge(string filePath) =>
        IsPoweredOn && File.Exists(filePath)
        && RunMedia(filePath, "Vic20_CartridgeInsertedFormat", () => _session.InsertCartridge(filePath));

    public bool EjectCartridge()
    {
        bool ejected = _session.EjectCartridge();
        OnMachineTick();
        Present();
        return ejected;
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
        Vic20TapeStatus tape = _session.ReadTapeStatus();
        return base.GetStatus() with
        {
            MountedDiskPath = _session.DiskPath,
            MountedTapePath = tape.Name is null ? null : _session.TapePath,
            TapeState = tape.Name is null ? null : DescribeTape(tape),
        };
    }

    protected override string DescribeUnavailableProfile(string profileId) =>
        Loc.Format("Vic20_RomMissingFormat", string.Join(", ", _session.MissingRoms(profileId)));

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e?.PropertyName == nameof(IsRunning) && _player is not null)
        {
            if (IsRunning)
            {
                _player.Start();
            }

            _player.SetPaused(!IsRunning);
        }
    }

    protected override void OnMachineTick()
    {
        // The base class can call this before the constructor above has finished.
        if (_session is null)
        {
            return;
        }

        // A save state or a profile change can bring other RAM blocks.
        OnPropertyChanged(nameof(HasRam0400));
        OnPropertyChanged(nameof(HasRam2000));
        OnPropertyChanged(nameof(HasRam4000));
        OnPropertyChanged(nameof(HasRamA000));
        OnPropertyChanged(nameof(IsRecordingWav));
        DiskStatusText = _session.DiskName is { } disk
            ? $"{disk} • {(_session.DiskWritable ? "RW" : "RO")}"
            : Loc.GetString("Vic20_NoDisk");
        Vic20TapeStatus tape = _session.ReadTapeStatus();
        TapeStatusText = tape.Name is null ? Loc.GetString("Vic20_NoTape") : DescribeTape(tape);
        CartridgeStatusText = _session.CartridgeDescription ?? Loc.GetString("Emulator_NoCartridge");
        NotesText = string.Join(Environment.NewLine,
            [
                .. _session.HasMachine ? Array.Empty<string>() : [DescribeUnavailableProfile(_session.SelectedProfileId)],
                .. _session.PendingInputCount > 0
                    ? new[] { Loc.Format("Vic20_PastePendingFormat", _session.PendingInputCount) }
                    : [],
                Loc.GetString("Vic20_Limitations"),
            ]);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _settings.SettingsChanged -= OnSettingsChanged;
            _player?.Dispose();
        }

        base.Dispose(disposing);
    }

    private static JoystickButtons ToButtons(bool up, bool down, bool left, bool right, bool fire) =>
        (up ? JoystickButtons.Up : 0) | (down ? JoystickButtons.Down : 0) | (left ? JoystickButtons.Left : 0)
        | (right ? JoystickButtons.Right : 0) | (fire ? JoystickButtons.Fire : 0);

    private static JoystickButtons ReadGamepad(GamepadState pad) => !pad.IsConnected
        ? JoystickButtons.None
        : ToButtons(
            pad.Buttons.HasFlag(GamepadButtons.DPadUp) || pad.LeftThumbY > StickThreshold,
            pad.Buttons.HasFlag(GamepadButtons.DPadDown) || pad.LeftThumbY < -StickThreshold,
            pad.Buttons.HasFlag(GamepadButtons.DPadLeft) || pad.LeftThumbX < -StickThreshold,
            pad.Buttons.HasFlag(GamepadButtons.DPadRight) || pad.LeftThumbX > StickThreshold,
            pad.Buttons.HasFlag(GamepadButtons.A));

    private static bool IsFileFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;

    private static string DescribeTape(Vic20TapeStatus tape) => string.Create(
        CultureInfo.InvariantCulture,
        $"{tape.Name} • {tape.Mode} • {tape.Position:mm\\:ss} / {tape.Length:mm\\:ss}{(tape.IsWritable ? " • RW" : " • RO")}");

    private bool RunMedia(string filePath, string? successKey, Action action)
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
        catch (Exception ex) when (IsFileFailure(ex) || ex is InvalidOperationException)
        {
            ReportFileError(filePath);
            OnMachineTick();
            return false;
        }
    }

    private bool SetRamBlock(Vic20RamBlocks block, bool attached)
    {
        Vic20RamBlocks blocks = attached ? _session.RamBlocks | block : _session.RamBlocks & ~block;
        if (blocks == _session.RamBlocks)
        {
            return true;
        }

        if (!_session.SetRamBlocks(blocks))
        {
            return false;
        }

        _ = _settings.UpdateAsync(settings => settings with
        {
            MachineProfiles = new Dictionary<string, string>(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [RamSettingKey] = ((int)blocks).ToString(CultureInfo.InvariantCulture),
            },
        });
        StatusMessage = string.Empty;
        AfterMachineReplaced();
        return true;
    }

    private void OnSettingsChanged(object? sender, UserSettings settings) => ApplyAudioSettings(settings);

    private void ApplyAudioSettings(UserSettings settings) =>
        _player?.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    private void OpenMedia(string filterKey, Func<string, bool> insert)
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString(filterKey) };
        if (dialog.ShowDialog() == true)
        {
            _ = insert(dialog.FileName);
        }
    }

    [RelayCommand]
    private void InsertDiskFile() => OpenMedia("Vic20_DiskFilter", path => InsertDisk(path));

    [RelayCommand]
    private void EjectDiskFile() => _ = EjectDisk();

    [RelayCommand]
    private void InsertTapeFile() => OpenMedia("Vic20_TapeFilter", LoadTape);

    [RelayCommand]
    private void NewTape()
    {
        SaveFileDialog dialog = new() { Filter = Loc.GetString("Vic20_TapeFilter"), OverwritePrompt = false, FileName = "vic20-tape.tap" };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (File.Exists(dialog.FileName))
        {
            StatusMessage = Loc.GetString("Vic20_TapeExists");
            return;
        }

        _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void Tape(string action) => _ = TapeControl(action);

    [RelayCommand]
    private void InsertCartridgeFile() => OpenMedia("Vic20_CartridgeFilter", InsertCartridge);

    [RelayCommand]
    private void EjectCartridgeFile() => _ = EjectCartridge();

    [RelayCommand]
    private void Restore() => _session.PressRestore();

    [RelayCommand]
    private void ToggleWavRecording()
    {
        if (IsRecordingWav)
        {
            _ = StopWavRecording();
            return;
        }

        SaveFileDialog dialog = new() { Filter = "WAV (*.wav)|*.wav", FileName = "vic20.wav" };
        if (dialog.ShowDialog() == true)
        {
            _ = StartWavRecording(dialog.FileName);
        }
    }
}
