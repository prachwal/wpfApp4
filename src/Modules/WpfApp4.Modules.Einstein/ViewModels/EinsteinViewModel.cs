using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Modules.Einstein.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Einstein.ViewModels;

public sealed partial class EinsteinViewModel : ProfileConfiguredRasterMachineViewModel,
    IEmulatorJoystickController, IEmulatorProfileSelector, IConsoleKeyHandler, IEmulatorSerialHost, IEmulatorPrinterController, IEmulatorPortsController
{
    private readonly EinsteinEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private string? _attemptedTapePath;

    public EinsteinViewModel(
        EinsteinEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, EinsteinModule.ModuleId, "Nav_Einstein", "8000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;
        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }
        SerialLink link = new(serialDevices ?? []);
        session.SerialSocket.Link = link;
        Serial = new SerialPortViewModel(link, localization, () => true);
        PrinterPanel = new PrinterPanelViewModel(this, localization,
            [.. PrinterProfiles.For(PrinterTransport.Centronics).Select(p => new PrinterPanelChoice(p.Id, p.Name))],
            session.SetPrinter, "EinsteinPrinter", "Einstein", titleKey: "Emulator_PrinterCentronicsTitle");

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "Einstein-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".einstate";
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("serial", "Serial (RS-232)", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "DB-25 RS-232C (8251A USART)"),
        new("parallel", "Parallel (Centronics)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "34-pin Centronics Printer"),
        new("floppy", "Floppy", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "Internal 3\" Floppy + External Shugart Bus"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "6-pin DIN RGB / Composite + AY-3-8910 Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion Bus", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "60-pin Tatung Pipe / 80-Column Expansion")
    ];
    public override PrinterPanelViewModel PrinterPanel { get; }
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public bool SetPrinter(string? id) => _session.SetPrinter(id);
    public byte[] RawPrintout() => _session.RawPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    public void ClearPrintout() => _session.ClearPrintout();
    protected override void OnMachineTick()
    {
        OnPropertyChanged(nameof(UserPort));
        OnPropertyChanged(nameof(IsUserPortAvailable));
        OnPropertyChanged(nameof(UserPortOutputText));
        OnPropertyChanged(nameof(UserPortInputText));
        OnPropertyChanged(nameof(UserPortReady));
        OnPropertyChanged(nameof(PrinterStatus));
        OnPropertyChanged(nameof(IsTapeLoaded));
        OnPropertyChanged(nameof(TapeName));
        OnPropertyChanged(nameof(MediaError));
        PrinterPanel.Refresh();
    }
    public override string InputLabel => Loc.GetString("Einstein_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_DebugZ80");

    public bool IsDiskInserted => _session.DiskPath(0) is not null;
    public string DiskName => _session.DiskPath(0) is { } path ? Path.GetFileName(path) : Loc.GetString("Einstein_NoDisk");
    public bool IsTapeLoaded => _session.TapePath is not null;
    public override EmulatorRuntimeStatus GetStatus() => base.GetStatus() with { TapeState = _session.TapeState };
    public string TapeName => _session.TapePath is { } path ? Path.GetFileName(path) : Loc.GetString("Einstein_NoTape");
    public string? MediaError => _session.LastError == "Einstein_InvalidTape" ? Loc.GetString("Einstein_InvalidTape")
        : _session.LastError == MediaInUseException.MessageKey && (_attemptedTapePath ?? _session.DiskPath(0)) is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];

    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port is not (1 or 2)) return false;
        JoystickButtons buttons = (up ? JoystickButtons.Up : 0)
            | (down ? JoystickButtons.Down : 0)
            | (left ? JoystickButtons.Left : 0)
            | (right ? JoystickButtons.Right : 0)
            | (fire ? JoystickButtons.Fire : 0);
        _session.SetJoystickButton(port, buttons, true);
        return true;
    }

    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        _attemptedTapePath = null;
        bool result = _session.InsertDisk(filePath, driveIndex);
        NotifyDiskChanged();
        return result;
    }

    public override bool EjectDisk(int driveIndex = 0)
    {
        bool result = _session.EjectDisk(driveIndex);
        NotifyDiskChanged();
        return result;
    }

    private void NotifyDiskChanged()
    {
        OnPropertyChanged(nameof(IsDiskInserted));
        OnPropertyChanged(nameof(DiskName));
        OnPropertyChanged(nameof(MediaError));
    }

    [RelayCommand]
    private void BrowseDisk()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("Einstein_DiskBrowseTitle"),
            Filter = _localization.GetString("Einstein_DiskFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) _ = InsertDisk(dialog.FileName);
    }

    [RelayCommand]
    private void EjectDisk0() => _ = EjectDisk();

    public override bool LoadTape(string filePath)
    {
        _attemptedTapePath = filePath;
        bool result = _session.LoadTape(filePath);
        NotifyTapeChanged();
        return result;
    }

    public override bool TapeControl(string action)
    {
        bool result = _session.TapeControl(action);
        NotifyTapeChanged();
        return result;
    }

    private void NotifyTapeChanged()
    {
        OnPropertyChanged(nameof(IsTapeLoaded));
        OnPropertyChanged(nameof(TapeName));
        OnPropertyChanged(nameof(MediaError));
    }

    [RelayCommand]
    private void BrowseTape()
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("Einstein_TapeBrowseTitle"),
            Filter = Loc.GetString("Einstein_TapeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void ControlTape(string action) => _ = TapeControl(action);

    [RelayCommand]
    private void EjectTape() => _ = TapeControl("eject");

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        _session.SetKey(key.ToString(), true);
        return true;
    }

    public void HandleKeyUp(Key key)
    {
        _session.SetKey(key.ToString(), false);
    }

    public void ReleaseKeys() { }

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);

    private void UpdateAudioSettings(UserSettings settings) =>
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    private static JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: EinsteinModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: EinsteinModule.ModuleId);
        if (!state.IsConnected)
        {
            return JoystickButtons.None;
        }

        IReadOnlyDictionary<string, string>? mappings = GamepadBindingEvaluator.ResolveMappings(
            settings, assignment, "joystick-1btn");

        JoystickButtons buttons = JoystickButtons.None;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Up", "DPadUp", state, threshold: 0.5) || state.LeftThumbY >= 0.5) buttons |= JoystickButtons.Up;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Down", "DPadDown", state, threshold: 0.5) || state.LeftThumbY <= -0.5) buttons |= JoystickButtons.Down;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Left", "DPadLeft", state, threshold: 0.5) || state.LeftThumbX <= -0.5) buttons |= JoystickButtons.Left;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Right", "DPadRight", state, threshold: 0.5) || state.LeftThumbX >= 0.5) buttons |= JoystickButtons.Right;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Fire", "A", state, threshold: 0.5)) buttons |= JoystickButtons.Fire;
        return buttons;
    }

    protected override void OnDisposing()
    {
        _session.HostGamepadForPort = null;
        Serial.Dispose();
        PrinterPanel.Dispose();
        _ = _session.StopWavRecording();
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
