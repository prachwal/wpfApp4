using System.IO;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Behaviors;
using WpfApp4.Modules.AtariSt.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.AtariSt;

public sealed partial class AtariStViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorJoystickController, IEmulatorPointerInput,
    IConsoleKeyHandler, IEmulatorPrinterController, IEmulatorPrinterNotifications, IPrinterExpansionHost, IEmulatorSerialHost, IEmulatorPortsController
{
    private readonly AtariStEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    private bool IsSteProfile => _session.SelectedProfileId.Contains("ste", StringComparison.OrdinalIgnoreCase);

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("midi", "MIDI In / Out / Thru", MachinePortKind.Midi, MachinePortGroup.SerialParallel, "2x 5-pin DIN (MC6850 ACIA)"),
        new("serial", "Serial (RS-232)", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "DB-25 RS-232 (MFP 68901)"),
        new("parallel", "Parallel (Centronics)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "DB-25 Centronics Printer"),
        new("joy-mouse", "Joy / Mouse", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "2x DE-9 (Mouse / Joystick 0-1)", IsHotPlugSupported: true),
        new("floppy-ext", "External Floppy (B:)", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "14-pin DIN (SF354 / SF314 Drive B:)"),
        new("acsi", "ACSI Hard Disk", MachinePortKind.HardDisk, MachinePortGroup.ExpansionStorage, "DB-19 ACSI DMA Port"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "13-pin DIN (RGB / Mono) + RF / YM2149 Audio"),
        new("ste-joy", "Enhanced Joy A / B (STe)", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "2x DB-15 Analog/Joypad (STe)", IsAvailable: IsSteProfile, IsHotPlugSupported: true),
        new("ste-audio", "Stereo Audio Out (STe)", MachinePortKind.Audio, MachinePortGroup.CoreAv, "2x RCA (8-bit DMA Stereo, STe)", IsAvailable: IsSteProfile)
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge-floppy", "Cartridge / Floppy", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "128 KB ROM Cartridge Slot + 3.5\" Floppy")
    ];
    private string? _attemptedDiskPath;
    private IRelayCommand? _ejectFloppyBCommand;
    public AtariStViewModel(AtariStEmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null, IWindowFullscreenService? fullscreenService = null,
        IPrintoutFullScreenService? printoutFullScreenService = null, IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, "atarist", "Nav_AtariSt", "000200", fullscreenService)
    {
        _session = session; _localization = localization; _settings = settings;
        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = stPort => ReadGamepadPort(gamepadInputService, _settings.Current, stPort);
        }
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => true);
        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "AtariST-Audio");
        Printout = new PrintoutPreviewViewModel(this, localization, printoutFullScreenService);
        PrinterPanel = new PrinterPanelViewModel(this, localization,
            [.. PrinterProfiles.For(PrinterTransport.Centronics).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))],
            SelectPrinter, "AtariSt_Printer", "atarist", titleKey: "Emulator_PrinterCentronicsTitle");
        _session.PrinterChanged += OnSessionPrinterChanged;
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }
    public override string StateFileExtension => ".atari-state";
    public override string InputLabel => Loc.GetString("AtariSt_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    public bool HasRom => _session.HasRom;
    public bool IsDiskInserted => _session.MountedDiskPath is not null;
    public string DiskName => _session.MountedDiskPath is { } path ? Path.GetFileName(path) : Loc.GetString("AtariSt_NoDisk");
    public bool IsFloppyBInserted => _session.MountedFloppyBDiskPath is not null;
    public string FloppyBDiskName => _session.MountedFloppyBDiskPath is { } path ? Path.GetFileName(path) : Loc.GetString("AtariSt_NoFloppyB");
    public bool IsAcsiDiskInserted => _session.MountedAcsiDiskPath is not null;
    public string AcsiDiskName => _session.MountedAcsiDiskPath is { } path ? Path.GetFileName(path) : Loc.GetString("AtariSt_NoAcsiDisk");
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _attemptedDiskPath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public override PrintoutPreviewViewModel Printout { get; }
    public override PrinterPanelViewModel PrinterPanel { get; }
    public event EventHandler? PrinterChanged;
    public IReadOnlyList<int> JoystickPorts { get; } = [0, 1];
    public string? JoystickUnavailableReason => null;
    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);
    public override EmulatorRuntimeStatus GetStatus() => base.GetStatus() with { MountedDiskPath = _session.MountedDiskPath };
    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        if (driveIndex == 0) _attemptedDiskPath = filePath;
        bool result = driveIndex == 0 ? _session.InsertDisk(filePath) : driveIndex == 1 && _session.InsertAcsiDisk(filePath);
        NotifyMediaProperties();
        return result;
    }
    public override bool EjectDisk(int driveIndex = 0)
    {
        if (driveIndex == 0) _attemptedDiskPath = null;
        bool result = driveIndex == 0 ? _session.EjectDisk() : driveIndex == 1 && _session.EjectAcsiDisk();
        NotifyMediaProperties();
        return result;
    }
    protected override void AfterStateRestored()
    {
        NotifyMediaProperties();
        base.AfterStateRestored();
    }
    protected override void OnMachineTick()
    {
        base.OnMachineTick();
        OnPropertyChanged(nameof(IsAcsiDiskInserted));
        OnPropertyChanged(nameof(AcsiDiskName));
    }
    private void NotifyMediaProperties()
    {
        OnPropertyChanged(nameof(IsDiskInserted));
        OnPropertyChanged(nameof(DiskName));
        OnPropertyChanged(nameof(IsFloppyBInserted));
        OnPropertyChanged(nameof(FloppyBDiskName));
        OnPropertyChanged(nameof(IsAcsiDiskInserted));
        OnPropertyChanged(nameof(AcsiDiskName));
        OnPropertyChanged(nameof(MediaError));
    }

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port is < 0 or > 1) return false;
        JoystickButtons state = (up ? JoystickButtons.Up : 0) | (down ? JoystickButtons.Down : 0)
            | (left ? JoystickButtons.Left : 0) | (right ? JoystickButtons.Right : 0) | (fire ? JoystickButtons.Fire : 0);
        _session.SetJoystick(port, state); return true;
    }
    public bool SetMouse(int deltaX, int deltaY, bool leftButton) => _session.SetMouse(deltaX, deltaY, leftButton);
    public bool SetLightPen(int x, int y, bool pressed) => false;
    public bool HandleKeyDown(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers)
    {
        _ = modifiers;
        return AtariStKeyboardMap.TryGetScancode(key, out byte scancode) && _session.SendKey(scancode, true);
    }
    public void HandleKeyUp(System.Windows.Input.Key key)
    {
        if (AtariStKeyboardMap.TryGetScancode(key, out byte scancode)) _session.SendKey(scancode, false);
    }
    public void ReleaseKeys() => _session.ReleaseKeys();
    public bool SetPrinter(string profileId, bool attached) => attached
        ? _session.SetPrinter(profileId)
        : _session.PrinterStatus?.ProfileId != profileId || _session.SetPrinter(null);
    public bool SelectPrinter(string? profileId) => _session.SetPrinter(string.IsNullOrEmpty(profileId) ? null : profileId);
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    public void ClearPrintout() => _session.ClearPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public byte[] RawPrintout() => _session.RawPrintout();

    [RelayCommand]
    private void InsertDisk()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("AtariSt_DiskBrowseTitle"),
            Filter = _localization.GetString("AtariSt_DiskFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) InsertDisk(dialog.FileName);
    }

    [RelayCommand]
    private void EjectDisk() => EjectDisk(0);

    public bool InsertFloppyB(string filePath)
    {
        _attemptedDiskPath = filePath;
        bool result = _session.InsertFloppyB(filePath);
        NotifyMediaProperties();
        return result;
    }

    public bool EjectFloppyB()
    {
        _attemptedDiskPath = null;
        bool result = _session.EjectFloppyB();
        NotifyMediaProperties();
        return result;
    }

    [RelayCommand]
    private void InsertFloppyB()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("AtariSt_DiskBrowseTitle"),
            Filter = _localization.GetString("AtariSt_DiskFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) _ = InsertFloppyB(dialog.FileName);
    }

    public IRelayCommand EjectFloppyBCommand => _ejectFloppyBCommand ??= new RelayCommand(() => _ = EjectFloppyB());

    [RelayCommand]
    private void InsertAcsiDisk()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("AtariSt_AcsiBrowseTitle"),
            Filter = _localization.GetString("AtariSt_AcsiFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) InsertDisk(dialog.FileName, 1);
    }

    [RelayCommand]
    private void EjectAcsiDisk() => EjectDisk(1);

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);
    private void OnSessionPrinterChanged(object? sender, EventArgs e)
    {
        PrinterChanged?.Invoke(this, EventArgs.Empty);
        Printout.Refresh();
    }
    private static JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int stPort)
    {
        int assignmentPort = stPort + 1;
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, assignmentPort, fallbackPort: 2, machineKey: "atarist");
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, assignmentPort, fallbackPort: 2, machineKey: "atarist");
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

    private void UpdateAudioSettings(UserSettings settings) => _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);
    protected override void OnDisposing()
    {
        _session.HostGamepadForPort = null;
        _session.StopWavRecording();
        Serial.Dispose();
        _audioPlayer.Dispose();
        PrinterPanel.Dispose();
        _session.PrinterChanged -= OnSessionPrinterChanged;
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
