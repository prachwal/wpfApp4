using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Modules.SordM5.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.SordM5.ViewModels;

public sealed partial class SordM5ViewModel : ProfileConfiguredRasterMachineViewModel,
    IEmulatorJoystickController, IEmulatorCartridgeController, IEmulatorProfileSelector, IConsoleKeyHandler, IEmulatorPrinterController, IEmulatorPrinterNotifications, IEmulatorDiskDrives,
    IEmulatorCopyExpansions, IEmulatorSerialHost, IEmulatorTapeWriter, IEmulatorPortsController
{
    private readonly SordM5EmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private IRelayCommand? _ejectCartridgeCommand;
    private readonly ExpansionSet<SordM5ViewModel> _expansions;
    public bool SaveTape(string filePath) => _session.SaveTape(filePath);

    public SordM5ViewModel(
        SordM5EmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, SordM5Module.ModuleId, "Nav_SordM5", "8000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;
        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }
        _expansions = new(this, SordM5Expansions.All, localization, NotifySerialExpansion, () => _ = Reset());
        SerialLink link = new(serialDevices ?? []);
        session.SerialSocket.Link = link;
        Serial = new SerialPortViewModel(link, localization, () => Si5Attached);
        PrinterPanel = new(this, localization, [.. PrinterProfiles.For(PrinterTransport.Centronics)
            .Append(PrinterProfiles.Find("sord-pt5")!).Select(p => new PrinterPanelChoice(p.Id, p.Name))],
            id => _session.SetPrinter(string.IsNullOrEmpty(id) ? null : id), "SordM5Printer", "SordM5", titleKey: "Emulator_PrinterCentronicsTitle");
        _session.PrinterChanged += OnPrinterChanged;

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "SordM5-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "8-pin DIN Cassette Interface"),
        new("joy1", "Joy 1", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Joystick Port 1", IsHotPlugSupported: true),
        new("joy2", "Joy 2", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DE-9 Joystick Port 2", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "Composite / RF Video + SN76489 Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge", "Cartridge Slot", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "44-pin Top Cartridge Slot"),
        new("expansion", "Expansion (SI-5 / FD-5 / PI-5)", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "50-pin Rear Expansion Bus (Serial / Floppy / Centronics)")
    ];
    public bool Si5Attached => _session.Si5Attached;
    public bool Si5ExternalMemorySelect => _session.Si5ExternalMemorySelect;
    public bool Pi5Attached => _session.Pi5Attached;
    public bool Fd5Available => _session.Fd5Available;
    public bool CanTogglePi5 => !Fd5Attached;
    public bool CanToggleFd5 => Fd5Available && !IsDiskInserted;
    public IReadOnlyList<EmulatorExpansion> Expansions => _expansions.Expansions;
    public IReadOnlyList<string> CopyExpansionIds => _expansions.CopyExpansionIds;
    public bool SetExpansionAttached(string id, bool attached) => _expansions.SetAttached(id, attached);
    internal bool SetSi5Attached(bool attached) => _session.SetSi5Attached(attached);
    internal bool SetSi5ExternalMemorySelect(bool external) => _session.SetSi5ExternalMemorySelect(external);
    internal bool SetPi5Attached(bool attached) => _session.SetPi5Attached(attached);
    internal bool SetFd5Attached(bool attached) => _session.SetFd5Attached(attached);

    [RelayCommand]
    private void ToggleSi5() => _ = SetExpansionAttached(SordM5Expansions.SerialId, !Si5Attached);
    [RelayCommand]
    private void ToggleSi5ExternalMemorySelect()
    {
        if (!SetExpansionAttached(SordM5Expansions.SerialExmId, !Si5ExternalMemorySelect)) NotifySerialExpansion();
    }
    [RelayCommand]
    private void TogglePi5()
    {
        _ = SetExpansionAttached(SordM5Expansions.ParallelId, !Pi5Attached);
        NotifySerialExpansion();
    }
    [RelayCommand]
    private void ToggleFd5()
    {
        _ = SetExpansionAttached(SordM5Expansions.DiskId, !Fd5Attached);
        NotifySerialExpansion();
    }

    private void NotifySerialExpansion()
    {
        OnPropertyChanged(nameof(Si5Attached));
        OnPropertyChanged(nameof(Si5ExternalMemorySelect));
        OnPropertyChanged(nameof(Pi5Attached));
        OnPropertyChanged(nameof(Fd5Attached));
        OnPropertyChanged(nameof(CanTogglePi5));
        OnPropertyChanged(nameof(CanToggleFd5));
        OnPropertyChanged(nameof(Expansions));
        Serial.Refresh();
    }

    protected override void RestoreQuickState(object state)
    {
        base.RestoreQuickState(state);
        NotifySerialExpansion();
    }

    protected override void RestoreStateBytes(string filePath, byte[] data)
    {
        base.RestoreStateBytes(filePath, data);
        NotifySerialExpansion();
    }

    public override string StateFileExtension => ".m5state";
    public override PrinterPanelViewModel PrinterPanel { get; }
    public event EventHandler? PrinterChanged;
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public byte[] RawPrintout() => _session.RawPrintout();
    public void ClearPrintout() => _session.ClearPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    private void OnPrinterChanged(object? sender, EventArgs e) => PrinterChanged?.Invoke(this, e);
    public override string InputLabel => Loc.GetString("SordM5_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_DebugZ80");

    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("SordM5_NoCartridge");
    public bool IsTapeLoaded => _session.TapePath is not null;
    public string TapeName => _session.TapePath is { } path ? Path.GetFileName(path) : Loc.GetString("SordM5_NoTape");
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _session.CartridgePath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];

    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    public override bool LoadTape(string filePath)
    {
        bool result = _session.LoadTape(filePath);
        NotifyTape();
        return result;
    }

    public override bool TapeControl(string action)
    {
        bool result = _session.TapeControl(action);
        NotifyTape();
        return result;
    }

    private void NotifyTape()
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
            Title = Loc.GetString("SordM5_TapeBrowseTitle"),
            Filter = Loc.GetString("SordM5_TapeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void ControlTape(string action) => _ = TapeControl(action);

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port is not (1 or 2)) return false;
        JoystickButtons buttons = (up ? JoystickButtons.Up : 0)
            | (down ? JoystickButtons.Down : 0)
            | (left ? JoystickButtons.Left : 0)
            | (right ? JoystickButtons.Right : 0)
            | (fire ? JoystickButtons.Fire : 0);
        _session.SetJoystick(port, buttons);
        return true;
    }

    public bool InsertCartridge(string filePath)
    {
        bool result = _session.InsertCartridge(filePath);
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        OnPropertyChanged(nameof(MediaError));
        return result;
    }

    public bool EjectCartridge()
    {
        bool result = _session.EjectCartridge();
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        OnPropertyChanged(nameof(MediaError));
        return result;
    }

    [RelayCommand]
    private void BrowseCartridge()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("SordM5_CartridgeBrowseTitle"),
            Filter = _localization.GetString("SordM5_CartridgeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertCartridge(dialog.FileName);
        }
    }

    public IRelayCommand EjectCartridgeCommand => _ejectCartridgeCommand ??= new RelayCommand(() => _ = EjectCartridge());

    public bool HandleKeyDown(Key key, ModifierKeys modifiers) => PcKeyWpfMapper.ForwardKeyDown(_session, key, modifiers);

    public void HandleKeyUp(Key key) => PcKeyWpfMapper.ForwardKeyUp(_session, key);

    public void ReleaseKeys() => _session.ReleaseAllKeys();

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);

    private void UpdateAudioSettings(UserSettings settings) =>
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    private static JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: SordM5Module.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: SordM5Module.ModuleId);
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
        _session.PrinterChanged -= OnPrinterChanged;
        PrinterPanel.Dispose();
        Serial.Dispose();
        _ = _session.StopWavRecording();
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
