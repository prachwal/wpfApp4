using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Modules;
using WpfApp4.Modules.Pc;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>IBM PC/XT/AT/386 screen: the shared raster machine screen plus profile, floppy drives, hard disk, CD-ROM, tape, ports, and hardware editor.</summary>
public sealed partial class PcViewModel : RasterMachineViewModel, IEmulatorExpansionController, IEmulatorCopyExpansions, IEmulatorHardDiskController,
    IEmulatorJoystickController, IConsoleKeyHandler, IEmulatorSerialHost, IEmulatorPointerInput, IEmulatorPrinterController, IEmulatorPrinterNotifications,
    IEmulatorPrinterFileOutput, IEmulatorFirstUseMedia, IEmulatorConfigurationController, IEmulatorHostFolderStatus, IEmulatorCdRomController, IEmulatorNetworkStatus,
    IEmulatorPcmWriteDiagnostics, IEmulatorPortsController
{
    private static readonly IReadOnlyList<int> JoystickPortList = [1];
    private static readonly IReadOnlyList<int> NoJoystickPorts = [];
    private static readonly BoardSwitches SwitchesDescriber = new(PcEmulatorSession.Catalog);

    private readonly PcEmulatorSession _session;
    private readonly ExpansionSet<PcViewModel> _expansions;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly WinMmPcmRecorder _audioRecorder;
    private readonly PcProfileMediaStore _profileMedia;
    private readonly INavigationService? _navigationService;
    private readonly IModuleCatalog? _moduleCatalog;
    private string? _hardDiskError;
    private string? _cdRomError;
    private string _lastProfileId;
    private bool _restoringProfileMedia;

    // Diff-snapshot cache to eliminate redundant PropertyChanged notifications and allocations in OnMachineTick().
    private CultureInfo? _lastCulture;
    private string? _lastFloppyAPath;
    private string? _lastFloppyBPath;
    private bool _lastFloppyAWritable;
    private bool _lastFloppyBWritable;
    private string? _lastHardDiskPath;
    private bool _lastHardDiskWritable;
    private bool _lastHasHardDisk;
    private bool _lastHasXtIde;
    private bool _lastXtIdeRomAvailable;
    private string? _lastCdPath;
    private bool _lastHasCdRom;
    private string? _lastTapePath;
    private bool _lastHasCassette;
    private bool _lastIsHalted;
    private PcConfigurationRefusal? _lastRefusal;
    private MachineConfiguration? _lastActiveConfiguration;
    private string _lastHostFolderStatus = string.Empty;
    private bool _lastHostFolderConsent;
    private string? _lastHostFolderError;
    private int _lastHostFolderConflictCount = -1;
    private int _lastHostFolderCount = -1;
    private int _lastConfiguredProblemsCount = -1;
    private bool _lastHasNetwork;
    private bool _lastNetworkConsent;
    private bool _lastCanAllowNetwork;
    private NetworkCountersSnapshot _lastNetSnapshot;
    private bool _lastHasCom1;
    private bool _lastHasCom2;
    private bool _lastHasSerialMouse;
    private bool _lastHasSerialCable;
    private bool _lastHasPs2Mouse;
    private bool _lastHasVirtMouse;
    private bool _lastHasLptPrinter;
    private string? _lastPrinterOutputFile;
    private IReadOnlyList<EmulatorExpansion>? _cachedExpansions;
    private bool _initialized;
    private bool _audioPaused;
    private AudioInputSource _audioInputSource = AudioInputSource.HostInput;

    /// <summary>Scan code of the key held down on the screen (0 when none); released with the key or when the screen loses focus.</summary>
    private byte _heldScanCode;
    private byte _heldModifier;
    private bool _modifierFromFlag;

    /// <summary>The serial port panel: COM1's cable (the link's peripherals: terminal, file, modem, BBS).</summary>
    public SerialPortViewModel Serial { get; }

    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("com1", "COM1", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "DB-9 / DB-25 RS-232 (0x3F8)", IsAvailable: _session.HasCom1),
        new("com2", "COM2", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "DB-9 / DB-25 RS-232 (0x2F8)", IsAvailable: _session.HasCom2),
        new("lpt1", "LPT1", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "DB-25 Centronics Parallel (0x378)", IsAvailable: _session.HasLptPrinter),
        new("gameport", "Gameport", MachinePortKind.Joystick, MachinePortGroup.GameControllers, "DB-15 Analog Joystick (0x201)", IsAvailable: _session.HasGameJoystick, IsHotPlugSupported: true),
        new("keyboard-mouse", "Keyboard / Mouse", MachinePortKind.Keyboard, MachinePortGroup.GameControllers,
            _session.HasPs2Mouse ? "5-pin DIN / PS/2 Keyboard & Mouse" : "5-pin DIN Keyboard / Serial Mouse"),
        new("video", "Video", MachinePortKind.Video, MachinePortGroup.CoreAv, "VGA / EGA / CGA / MDA"),
        new("audio", "Audio", MachinePortKind.Audio, MachinePortGroup.CoreAv,
            _session.HasSoundBlaster ? "PC Speaker / AdLib / Sound Blaster" : (_session.HasAdLib ? "PC Speaker / AdLib" : "PC Speaker"))
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("floppy-ide", "Floppy / IDE", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "FDC (A:/B:) & XT-IDE / ATA Controller"),
        new("isa", "ISA Expansion Slots", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "8-bit / 16-bit ISA Bus Slots")
    ];

    public void SetPcmWriteDiagnostics(bool enabled, bool reset) => _session.SetPcmWriteDiagnostics(enabled, reset);

    public EmulatorPcmWriteSnapshot GetPcmWriteSnapshot() => _session.GetPcmWriteSnapshot();

    public PcViewModel(
        PcEmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        PcProfileMediaStore? profileMedia = null,
        INavigationService? navigationService = null,
        IModuleCatalog? moduleCatalog = null,
        IWindowFullscreenService? fullscreenService = null,
        IPrintoutFullScreenService? printoutFullScreenService = null,
        IProfileVerificationService? verification = null,
        IGamepadInputService? gamepadInputService = null)
        : base(session, userSettingsService, localizationService, PcExpansions.MachineId, "Nav_Pc", "0000", fullscreenService)
    {
        _session = session;
        _profileMedia = profileMedia ?? new PcProfileMediaStore();
        _navigationService = navigationService;
        _moduleCatalog = moduleCatalog;
        _lastProfileId = session.SelectedProfileId;
        session.ImageRoot = ImageLibrary.Discover().RootDirectory;
        _settings = userSettingsService;
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localizationService, () => _session.HasSerialCable);
        Printout = new PrintoutPreviewViewModel(this, localizationService, printoutFullScreenService);
        PcPrinterPanel = new PrinterPanelViewModel(this, localizationService, [], null, "PcPrinter", "pc", showSelector: false);
        HardwareEditor = new MachineConfigurationEditorViewModel(localizationService, verification);
        HardwareEditor.PropertyChanged += OnHardwareEditorPropertyChanged;

        _expansions = new(this, PcExpansions.All, localizationService, InvalidateExpansions, () => Reset());
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, PcEmulatorSession.AudioSampleRate, "PC-Audio");
        _audioRecorder = new WinMmPcmRecorder(_session.WriteAudioInputSamples, PcEmulatorSession.AudioSampleRate, "PC-AudioIn");
        _settings.SettingsChanged += OnUserSettingsChanged;
        _session.ConfigurationChanged += OnSessionConfigurationChanged;
        localizationService.LanguageChanged += OnPcLanguageChanged;

        SyncAudioFromSettings(_settings.Current);
        if (gamepadInputService is not null)
        {
            _session.HostGamepad = () => _session.HasGameJoystick
                ? ReadGamepadPort(gamepadInputService, _settings.Current, port: 1)
                : JoystickButtons.None;
        }

        if (!session.HasBios)
        {
            StatusMessage = Loc.Format("Pc_RomMissing", session.BiosLocation);
        }

        HardwareEditor.Attach(this, this);
        RebuildPcSummary();
        _initialized = true;
        if (_session.HardDiskPath is null && _session.FloppyPath(0) is null)
        {
            RestoreSavedProfileMedia();
        }

        RefreshState(forceAll: true);
    }

    protected override IWavRecordingSession? WavSession => _session;

    public override bool UseRightPanelScrollViewer => false;

    public override double RightPanelMaxWidth => 520;

    public override bool ShowCommandInput => false;

    public override PrintoutPreviewViewModel Printout { get; }

    /// <summary>LPT1 printer panel rendered inside the Ports &amp; I/O tab rather than above the PC tab strip.</summary>
    public PrinterPanelViewModel PcPrinterPanel { get; }

    /// <summary>Shared configuration editor for the Hardware &amp; Cards tab.</summary>
    public MachineConfigurationEditorViewModel HardwareEditor { get; }

    public ConfigurationCatalog Catalog => PcEmulatorSession.Catalog;

    public MachineConfiguration Configuration => _session.Configuration;

    public MachineConfiguration? ActiveConfiguration => _session.ActiveConfiguration;

    public bool ResetPending => HardwareEditor?.ResetPending ?? false;

    [ObservableProperty]
    public partial int ActiveSideTabIndex { get; set; }

    partial void OnActiveSideTabIndexChanged(int value)
    {
        if (!_initialized)
        {
            return;
        }

        if (value == 0)
        {
            RefreshMediaTabLazy(force: true);
        }
        else if (value == 2)
        {
            RefreshPortsTabLazy(force: true);
        }
    }

    /// <summary>Stores the configuration; the machine takes it at the next power-on or reset. False for a board the PC catalog does not have.</summary>
    public bool SetConfiguration(MachineConfiguration configuration)
    {
        bool stored = _session.SetConfiguration(configuration);
        OnMachineTick();
        return stored;
    }

    /// <summary>Why the last start from the stored configuration was refused, in the user's language; null when it was not.</summary>
    public string? ConfigurationRefusal => DescribeRefusal();

    private void OnSessionConfigurationChanged(object? sender, EventArgs e)
    {
        if (!_restoringProfileMedia && !string.Equals(_lastProfileId, _session.SelectedProfileId, StringComparison.OrdinalIgnoreCase))
        {
            _lastProfileId = _session.SelectedProfileId;
            EnsureProfileBootMedia(replaceForProfileSwitch: PcHardwareMapper.ConfiguredImages(_session.Configuration).Count == 0);
        }

        OnPropertyChanged(nameof(Configuration));
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
        OnPropertyChanged(nameof(RomNoteText));
        InvalidateExpansions();
        OnPropertyChanged(nameof(HasAdLib));
        OnPropertyChanged(nameof(HasSoundBlaster));
        OnPropertyChanged(nameof(HasCovox));
        OnPropertyChanged(nameof(HasGameJoystick));
        OnPropertyChanged(nameof(HasCom1));
        OnPropertyChanged(nameof(HasCom2));
        OnPropertyChanged(nameof(HasAnyCom));
        OnPropertyChanged(nameof(HasSerialCable));
        OnPropertyChanged(nameof(HasSerialMouse));
        OnPropertyChanged(nameof(IsSerialCableBlockedByMouse));
        OnPropertyChanged(nameof(IsSerialCableOnCom2WithMouse));
        OnPropertyChanged(nameof(SerialSectionHeader));
        OnPropertyChanged(nameof(HasPs2Mouse));
        OnPropertyChanged(nameof(HasVirtMouse));
        OnPropertyChanged(nameof(HostMouseActive));
        OnPropertyChanged(nameof(HostMouseUsesAbsolute));
        OnPropertyChanged(nameof(HasLptPrinter));
        OnPropertyChanged(nameof(IsAt));
        RebuildPcSummary();
        if (_audioPlayer.IsRunning)
        {
            if (_session.HasSoundBlaster && _audioInputSource != AudioInputSource.OutputLoopback)
            {
                _audioRecorder.Start();
            }
            else
            {
                _audioRecorder.Stop();
            }
        }

        RefreshState(forceAll: true);
    }

    protected override void StartAudio()
    {
        _audioPlayer.Start();
        if (_session.HasSoundBlaster && _audioInputSource != AudioInputSource.OutputLoopback)
        {
            _audioRecorder.Start();
        }
    }

    protected override void StopAudio()
    {
        _audioPlayer.Stop();
        _audioRecorder.Stop();
    }

    protected override void SetAudioPaused(bool paused)
    {
        _audioPaused = paused;
        _audioPlayer.SetPaused(paused);
        _audioRecorder.SetPaused(paused || _audioInputSource == AudioInputSource.OutputLoopback);
    }

    /// <summary>Function keys F1–F10 go to the XT keyboard as make/break codes; other keys keep the text path.</summary>
    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        byte modifier = PcKeyboardMap.ModifierScanCode(key);
        if (modifier != 0)
        {
            // Alt stays down beside the next key (the single held key below is released on its own), so Alt+F1 reaches the BIOS as a chord.
            if (_heldModifier != modifier)
            {
                _heldModifier = modifier;
                _ = _session.SetKey(modifier, down: true);
            }

            return true;
        }

        ModifierKeys activeChord = modifiers & (ModifierKeys.Alt | ModifierKeys.Control);
        if (key == Key.RightAlt && activeChord == (ModifierKeys.Alt | ModifierKeys.Control) && _heldModifier == PcKeyboardMap.ModifierScanCode(Key.LeftCtrl))
        {
            // Windows emits LeftCtrl with RightAlt for AltGr; release the temporary Ctrl so the following text uses the text path.
            ReleaseModifier();
            return false;
        }

        byte scanCode = PcKeyboardMap.ScanCode(key);
        if (scanCode == 0) return false;
        bool isLetter = key is >= Key.A and <= Key.Z;
        if (isLetter && (_heldModifier == 0 && activeChord == ModifierKeys.None || activeChord == (ModifierKeys.Alt | ModifierKeys.Control))) return false;
        if (_heldScanCode == scanCode) return true; // autorepeat systemu: ten sam klawisz jest już wciśnięty
        ReleaseKey();
        if (activeChord != ModifierKeys.None && _heldModifier == 0)
        {
            // A chord whose modifier arrived only as a flag (for example injected key events): press it for this key alone.
            Key modifierKey = (activeChord & ModifierKeys.Control) != 0 ? Key.LeftCtrl : Key.LeftAlt;
            _heldModifier = PcKeyboardMap.ModifierScanCode(modifierKey);
            _modifierFromFlag = true;
            _ = _session.SetKey(_heldModifier, down: true);
        }

        _heldScanCode = scanCode;
        _ = _session.SetKey(scanCode, down: true);
        return true;
    }

    public void HandleKeyUp(Key key)
    {
        byte modifier = PcKeyboardMap.ModifierScanCode(key);
        if (modifier != 0)
        {
            ReleaseModifier();
            return;
        }

        byte scanCode = PcKeyboardMap.ScanCode(key);
        if (scanCode == 0 || _heldScanCode != scanCode) return;
        ReleaseKey();
    }

    public void ReleaseKeys()
    {
        ReleaseKey();
        ReleaseModifier();
    }

    private void ReleaseKey()
    {
        if (_heldScanCode == 0) return;
        _ = _session.SetKey(_heldScanCode, down: false);
        _heldScanCode = 0;
        if (_modifierFromFlag) ReleaseModifier();
    }

    private void ReleaseModifier()
    {
        _modifierFromFlag = false;
        if (_heldModifier == 0) return;
        _ = _session.SetKey(_heldModifier, down: false);
        _heldModifier = 0;
    }

    /// <summary>The game port's socket is the only joystick port of the IBM PC (port 1), present while the card is fitted.</summary>
    public IReadOnlyList<int> JoystickPorts => _session.HasGameJoystick ? JoystickPortList : NoJoystickPorts;

    /// <summary>MCP-facing message (English, as the ZX Spectrum's Kempston note).</summary>
    public string? JoystickUnavailableReason => _session.HasGameJoystick
        ? null
        : "The game port is not fitted. Use set_expansion with expansionId=game-joystick and attached=true.";

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port != 1 || !_session.HasGameJoystick) return false;
        JoystickButtons buttons = JoystickButtons.None;
        if (up) buttons |= JoystickButtons.Up;
        if (down) buttons |= JoystickButtons.Down;
        if (left) buttons |= JoystickButtons.Left;
        if (right) buttons |= JoystickButtons.Right;
        if (fire) buttons |= JoystickButtons.Fire;
        _session.SetJoystick(buttons);
        return true;
    }

    private static JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: PcExpansions.MachineId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: PcExpansions.MachineId);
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

    /// <summary>The IBM PC/AT 5170 profile: its WD1003 and EGA are on the board, and most XT cards are not offered.</summary>
    public bool IsAt => _session.IsAt;

    /// <summary>True when either XT-IDE or the AT's built-in WD1003 controller is present.</summary>
    public bool HasHardDisk => _session.HasHardDisk;

    /// <summary>True on XT boards where the user can toggle the ISA XT-IDE card.</summary>
    public bool CanToggleXtIde => !_session.IsAt;

    public override void OnNavigatedTo()
    {
        if (_session.HardDiskPath is null && _session.FloppyPath(0) is null)
        {
            EnsureProfileBootMedia();
            RefreshState(forceAll: true);
        }

        base.OnNavigatedTo();
    }

    /// <summary>
    /// First use of a new copy: restores saved per-profile media or mounts default boot media from candidate directories
    /// (see <see cref="PcEmulatorSession.MountDefaultHardDisk"/>, <see cref="PcEmulatorSession.MountDefaultFloppy"/>; folders in <c>docs/emulation/pc-default-media.md</c>).
    /// </summary>
    public void MountFirstUseMedia()
    {
        EnsureProfileBootMedia();
        RefreshState(forceAll: true);
    }

    private void RestoreSavedProfileMedia()
    {
        if (_restoringProfileMedia || _profileMedia.GetEntry(_session.SelectedProfileId) is not { } saved)
        {
            return;
        }

        _restoringProfileMedia = true;
        try
        {
            ApplySavedEntry(saved);
        }
        finally
        {
            _restoringProfileMedia = false;
        }
    }

    private void ApplySavedEntry(PcProfileMediaEntry saved)
    {
        RestoreSavedFloppy(0, saved.FloppyAPath, saved.FloppyAWritable);
        RestoreSavedFloppy(1, saved.FloppyBPath, saved.FloppyBWritable);

        if (_session.HasCdRom && _session.CdPath is null && !string.IsNullOrWhiteSpace(saved.CdRomPath) && File.Exists(saved.CdRomPath))
        {
            _ = _session.InsertCdRom(saved.CdRomPath);
        }

        if (_session.HardDiskPath is null
            && !_session.HostFolders.ContainsKey(PcEmulatorSession.HardDiskSlot)
            && !string.IsNullOrWhiteSpace(saved.HardDiskPath)
            && File.Exists(saved.HardDiskPath))
        {
            if (!_session.HasHardDisk && !_session.IsAt)
            {
                _ = SetExpansionAttached(CardIds.Hdc, true);
            }

            if (_session.HasHardDisk)
            {
                _ = _session.InsertHardDisk(saved.HardDiskPath, saved.HardDiskWritable)
                    || (saved.HardDiskWritable && _session.InsertHardDisk(saved.HardDiskPath, writable: false));
            }
        }
    }

    private void EnsureProfileBootMedia(bool replaceForProfileSwitch = false)
    {
        if (_restoringProfileMedia)
        {
            return;
        }

        _restoringProfileMedia = true;
        try
        {
            if (replaceForProfileSwitch)
            {
                _ = _session.EjectHardDisk();
                _ = _session.EjectDisk(0);
                _ = _session.EjectDisk(1);
                _ = _session.EjectCdRom();
            }

            if (_profileMedia.GetEntry(_session.SelectedProfileId) is { } saved)
            {
                ApplySavedEntry(saved);
            }

            IReadOnlyList<string> candidateDirectories = _session.CandidateImageDirectories(_session.ImageFolderKey);

            if (_session.HardDiskPath is null && !_session.HostFolders.ContainsKey(PcEmulatorSession.HardDiskSlot))
            {
                if (_session.HasHardDisk)
                {
                    _ = TryMountDefaultHardDisk(candidateDirectories);
                }
                else if (!_session.IsAt)
                {
                    _ = TryMountDefaultFloppy(candidateDirectories);
                    if (_session.FloppyPath(0) is null && _session.XtIdeRomAvailable && candidateDirectories.Count > 0)
                    {
                        if (SetExpansionAttached(CardIds.Hdc, true) && !TryMountDefaultHardDisk(candidateDirectories))
                        {
                            _ = SetExpansionAttached(CardIds.Hdc, false);
                        }
                    }
                }
            }

            if (_session.HardDiskPath is null && _session.FloppyPath(0) is null)
            {
                _ = TryMountDefaultFloppy(candidateDirectories);
            }

            if (_session.HasCdRom && _session.CdPath is null)
            {
                foreach (string directory in candidateDirectories)
                {
                    if (_session.MountDefaultCdRom(directory))
                    {
                        break;
                    }
                }
            }
        }
        finally
        {
            _restoringProfileMedia = false;
        }
    }

    private void RestoreSavedFloppy(int driveIndex, string? path, bool writable)
    {
        if (_session.FloppyPath(driveIndex) is not null || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        if (_session.IsFloppyWritable(driveIndex) != writable)
        {
            _ = _session.SetFloppyWritable(driveIndex, writable);
        }

        if (!_session.InsertDisk(path, driveIndex) && writable)
        {
            _ = _session.SetFloppyWritable(driveIndex, false);
            _ = _session.InsertDisk(path, driveIndex);
        }
    }

    private bool TryMountDefaultHardDisk(IReadOnlyList<string> candidateDirectories)
    {
        foreach (string directory in candidateDirectories)
        {
            if (_session.MountDefaultHardDisk(directory))
            {
                return true;
            }
        }

        return false;
    }

    private bool TryMountDefaultFloppy(IReadOnlyList<string> candidateDirectories)
    {
        foreach (string directory in candidateDirectories)
        {
            if (_session.MountDefaultFloppy(directory))
            {
                return true;
            }
        }

        return false;
    }

    public bool HasAdLib => _session.HasAdLib;

    public bool HasSoundBlaster => _session.HasSoundBlaster;

    public bool HasCovox => _session.HasCovox;

    public bool HasGameJoystick => _session.HasGameJoystick;

    public bool HasCom1 => _session.HasCom1;

    public bool HasCom2 => _session.HasCom2;

    public bool HasAnyCom => _session.HasCom1 || _session.HasCom2;

    public bool HasSerialCable => _session.HasSerialCable;

    public bool HasSerialMouse => _session.HasSerialMouse;

    public bool IsSerialCableBlockedByMouse => _session.HasSerialMouse && !_session.HasSerialCable;

    public bool IsSerialCableOnCom2WithMouse => _session.HasSerialMouse && _session.HasSerialCable && _session.HasCom2 && !_session.SerialMouseOnCom2;

    public string SerialSectionHeader => _session.HasCom2
        ? (_session.HasSerialMouse && !_session.SerialMouseOnCom2 ? Loc["Pc_Section_Com2"] : Loc["Pc_Section_Com1Com2"])
        : Loc["Pc_Section_Com1"];

    public bool HasPs2Mouse => _session.HasPs2Mouse;

    public bool HasVirtMouse => _session.HasVirtMouse;

    public bool HasLptPrinter => _session.HasLptPrinter;

    public bool HasCassette => _session.HasCassette;

    // ExpansionSet resets the machine after these (ResetsMachine: true).
    public bool SetCom1(bool fitted) => _session.SetCom1(fitted);

    public bool SetSerialMouse(bool fitted) => _session.SetSerialMouse(fitted);

    public bool SetLptPrinter(bool fitted) => _session.SetLptPrinter(fitted);

    public bool SetCassette(bool fitted) => _session.SetCassette(fitted);

    /// <summary>Host mouse for the Microsoft mouse on COM1 (MCP set_mouse); false when it is not fitted.</summary>
    public bool SetMouse(int deltaX, int deltaY, bool leftButton) => _session.MoveMouse(deltaX, deltaY, leftButton);

    /// <summary>The IBM PC has no light pen.</summary>
    public bool SetLightPen(int x, int y, bool pressed) => false;

    public PrinterStatus? PrinterStatus => _session.PrinterStatus;

    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);

    public void ClearPrintout()
    {
        _session.ClearPrintout();
        PcPrinterPanel.Refresh();
    }

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();

    public byte[] RawPrintout() => _session.RawPrintout();

    public string? PrinterOutputFile => _session.PrinterOutputFile;

    public string PrinterOutputFileText => PrinterOutputFile is { } path
        ? Loc.Format("Pc_PrinterFileAttached", path)
        : Loc.GetString("Pc_PrinterFileNone");

    public void SetPrinterOutputFile(string? filePath)
    {
        _session.SetPrinterOutputFile(filePath);
        _lastPrinterOutputFile = _session.PrinterOutputFile;
        OnPropertyChanged(nameof(PrinterOutputFile));
        OnPropertyChanged(nameof(PrinterOutputFileText));
        UpdatePortsNetworkBadge();
    }

    [RelayCommand]
    private void ChoosePrinterFile()
    {
        SaveFileDialog dialog = new()
        {
            Title = Loc.GetString("Pc_PrinterFileTitle"),
            FileName = "pc-printer.txt",
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
            OverwritePrompt = false,
        };

        if (FileDialogs.Show(dialog))
        {
            AttachPrinterFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void DetachPrinterFile() => AttachPrinterFile(null);

    private void AttachPrinterFile(string? filePath)
    {
        try
        {
            SetPrinterOutputFile(filePath);
            StatusMessage = PrinterOutputFileText;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            StatusMessage = ex.Message;
        }
    }

    public event EventHandler? PrinterChanged
    {
        add => _session.PrinterChanged += value;
        remove => _session.PrinterChanged -= value;
    }

    public override bool LoadTape(string filePath)
    {
        bool loaded = _session.LoadTape(filePath);
        StatusMessage = loaded ? string.Empty : DescribeError(_session.LastError, filePath);
        OnMachineTick();
        return loaded;
    }

    public override bool TapeControl(string action)
    {
        bool done = _session.TapeControl(action);
        OnMachineTick();
        return done;
    }

    // ExpansionSet resets the machine and refreshes Expansions after these (ResetsMachine: true).
    public bool SetAdLib(bool fitted) => _session.SetAdLib(fitted);

    public bool SetSoundBlaster(bool fitted) => _session.SetSoundBlaster(fitted);

    public bool SetCovox(bool fitted) => _session.SetCovox(fitted);

    public bool SetGameJoystick(bool fitted) => _session.SetGameJoystick(fitted);

    private void OnUserSettingsChanged(object? sender, UserSettings settings) => SyncAudioFromSettings(settings);

    private void SyncAudioFromSettings(UserSettings settings)
    {
        _audioInputSource = settings.AudioInputSource;
        _audioPlayer.UpdateSettings(
            settings.AudioDeviceId,
            settings.AudioVolumePercent,
            settings.AudioMuted,
            settings.AudioOutputChannelMode,
            sampleRate: PcEmulatorSession.AudioSampleRate,
            bufferMs: settings.AudioOutputBufferMs);
        _audioRecorder.UpdateSettings(
            settings.AudioInputDeviceId,
            settings.AudioInputChannelMode,
            settings.AudioInputVolumePercent,
            settings.AudioInputSampleRate,
            settings.AudioInputBitsPerSample);
        _session.SetSoundBlasterInputSource((SoundBlasterInputSource)settings.AudioInputSource);
        _session.SetSoundBlasterInputSampleRate(settings.AudioInputSampleRate);

        bool disableHostCapture = settings.AudioInputSource == AudioInputSource.OutputLoopback;
        _audioRecorder.SetPaused(_audioPaused || disableHostCapture);
        if (_audioPlayer.IsRunning)
        {
            if (_session.HasSoundBlaster && !disableHostCapture)
            {
                _audioRecorder.Start();
            }
            else
            {
                _audioRecorder.Stop();
            }
        }
    }

    private void OnPcLanguageChanged(object? sender, CultureInfo culture)
    {
        RebuildPcSummary();
        InvalidateExpansions();
        OnPropertyChanged(nameof(SerialSectionHeader));
        RefreshState(forceAll: true);
    }

    private void OnHardwareEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MachineConfigurationEditorViewModel.ResetPending) or null or "")
        {
            OnPropertyChanged(nameof(ResetPending));
            RebuildPcSummary();
        }
    }

    protected override void OnDisposing()
    {
        _session.HostGamepad = null;
        base.OnDisposing();
        _ = _session.StopWavRecording();
        _audioPlayer.Dispose();
        _audioRecorder.Dispose();
        _settings.SettingsChanged -= OnUserSettingsChanged;
        _session.ConfigurationChanged -= OnSessionConfigurationChanged;
        Loc.LanguageChanged -= OnPcLanguageChanged;
        HardwareEditor.PropertyChanged -= OnHardwareEditorPropertyChanged;
        HardwareEditor.Dispose();
        PcPrinterPanel.Dispose();
    }

    public override string StateFileExtension => ".pcstate";

    public override string InputLabel => Loc.GetString("Pc_InputLabel");

    public override string DebuggerButtonText => Loc.GetString("Pc_DebugButton");

    [ObservableProperty]
    public partial string FloppyAText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FloppyBText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasFloppyA { get; private set; }

    [ObservableProperty]
    public partial bool HasFloppyB { get; private set; }

    [ObservableProperty]
    public partial DriveActivity FloppyAActivity { get; private set; }

    [ObservableProperty]
    public partial DriveActivity FloppyBActivity { get; private set; }

    [ObservableProperty]
    public partial string HardDiskText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasHardDiskMedia { get; private set; }

    [ObservableProperty]
    public partial DriveActivity HardDiskActivity { get; private set; }

    [ObservableProperty]
    public partial string MachineNoteText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string XtIdeNoteText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasTapeInserted { get; private set; }

    [ObservableProperty]
    public partial string TapePathText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial PcHardwareSummary PcSummary { get; private set; } = PcHardwareSummary.Empty;

    [ObservableProperty]
    public partial string BoardSummaryText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string HardwareBadgeText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string FloppyBadgeText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string MassStorageBadgeText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string HostFolderBadgeText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string CassetteBadgeText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string PortsNetworkBadgeText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasHostFolderErrors { get; private set; }

    [ObservableProperty]
    public partial bool HasHostFolderConflicts { get; private set; }

    [ObservableProperty]
    public partial string HostFoldersSummaryText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfiguredMediaProblemsText { get; private set; } = string.Empty;

    public string RomNoteText => Loc.Format("Pc_RomNote", _session.RomFolderName, _session.BiosFileName);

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
            bool changed = _session.SetHardDiskWritable(value);
            if (changed && !_restoringProfileMedia && _session.HardDiskPath is { } path)
            {
                _profileMedia.SetHardDisk(_session.SelectedProfileId, path, value);
            }

            StatusMessage = DescribeError(_session.LastError, _session.HardDiskPath ?? string.Empty);
            OnMachineTick();
        }
    }

    /// <summary>Consent box of the panel: share the configured host folder with the guest. Off for every new copy and never kept.</summary>
    public bool HostFolderConsent
    {
        get => _session.HostFolderConsent;
        set
        {
            _session.HostFolderConsent = value;
            OnMachineTick();
        }
    }

    public string HostFolderStatus => _session.HostFolderStatus;

    /// <summary>Name typed for "New folder"; created directly below the image directory.</summary>
    [ObservableProperty]
    public partial string NewHostFolderName { get; set; } = string.Empty;

    /// <summary>Why the last "Choose folder" / "New folder" was refused; empty when it worked.</summary>
    [ObservableProperty]
    public partial string HostFolderActionMessage { get; private set; } = string.Empty;

    [RelayCommand]
    private void ChooseHostFolder()
    {
        OpenFolderDialog dialog = new() { InitialDirectory = _session.ImageRoot };
        if (FileDialogs.Show(dialog))
        {
            FinishHostFolderAction(_session.ChooseHostFolder(dialog.FolderName), "Pc_HostFolder_OutsideRoot");
        }
    }

    [RelayCommand]
    private void NewHostFolder() =>
        FinishHostFolderAction(_session.CreateHostFolder(NewHostFolderName), "Pc_HostFolder_BadName");

    private void FinishHostFolderAction(string? refusal, string refusalKey)
    {
        HostFolderActionMessage = refusal is null ? string.Empty : Loc.GetString(refusal.Contains("outside", StringComparison.Ordinal) ? "Pc_HostFolder_OutsideRoot" : refusalKey);
        OnMachineTick();
    }

    public IReadOnlyDictionary<string, string> HostFolders => _session.HostFolders;

    public string? HostFolderError => _session.HostFolderError;

    public IReadOnlyList<string> HostFolderConflicts => _session.HostFolderConflicts;

    public IReadOnlyList<string> ConfiguredMediaProblems => _session.ConfiguredMediaProblems;

    /// <summary>The consent box and its status line show only when the configuration has a host folder.</summary>
    public bool ShowsHostFolder => _session.HostFolderStatus != PcEmulatorSession.HostFolderNone;

    public string HostFolderStatusText => _session.HostFolderStatus switch
    {
        PcEmulatorSession.HostFolderNoConsent => Loc.GetString("Pc_HostFolder_NoConsent"),
        PcEmulatorSession.HostFolderReady => Loc.GetString("Pc_HostFolder_Ready"),
        PcEmulatorSession.HostFolderMounted => Loc.GetString("Pc_HostFolder_Mounted"),
        PcEmulatorSession.HostFolderMissing => Loc.GetString("Pc_HostFolder_Missing"),
        PcEmulatorSession.HostFolderBusy => Loc.GetString("Pc_HostFolder_Busy"),
        PcEmulatorSession.HostFolderRefused => Loc.GetString("Pc_HostFolder_Refused"),
        _ => string.Empty,
    };

    /// <summary>The XT-IDE card in the expansion slot; changing it resets the machine.</summary>
    public bool HasXtIde
    {
        get => _session.HasXtIde;
        set => _ = SetExpansionAttached(CardIds.Hdc, value);
    }

    public IReadOnlyList<EmulatorExpansion> Expansions => _cachedExpansions ??= _expansions.Expansions;

    private void InvalidateExpansions()
    {
        _cachedExpansions = null;
        OnPropertyChanged(nameof(Expansions));
    }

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
        bool changed = _session.SetXtIde(fitted);
        OnMachineTick();
        return changed;
    }

    /// <summary>Why the configuration refuses fitting or removing the expansion (a <c>Pc_Unavailable_*</c> key), or null.</summary>
    public string? UnavailableKey(string expansionId, bool fitted) => _session.UnavailableKey(expansionId, fitted);

    public bool IsFloppyWritable(int driveIndex) => _session.IsFloppyWritable(driveIndex);

    public bool SetFloppyWritable(int driveIndex, bool writable)
    {
        bool changed = _session.SetFloppyWritable(driveIndex, writable);
        StatusMessage = changed ? string.Empty : DescribeError(_session.LastError, _session.FloppyPath(driveIndex) ?? string.Empty);
        if (changed)
        {
            if (!_restoringProfileMedia && _session.FloppyPath(driveIndex) is { } path)
            {
                _profileMedia.SetFloppy(_session.SelectedProfileId, driveIndex, path, writable);
            }

            InvalidateExpansions();
        }

        OnMachineTick();
        return changed;
    }

    /// <summary>Drive A: (0) or B: (1); the image is held by the drive until it is ejected.</summary>
    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool inserted = _session.InsertDisk(filePath, driveIndex);
        if (inserted && !_restoringProfileMedia)
        {
            _profileMedia.SetFloppy(_session.SelectedProfileId, driveIndex, filePath, _session.IsFloppyWritable(driveIndex));
        }

        StatusMessage = inserted ? string.Empty : DescribeError(_session.LastError, filePath);
        OnMachineTick();
        return inserted;
    }

    public override bool EjectDisk(int driveIndex = 0)
    {
        bool ejected = _session.EjectDisk(driveIndex);
        if (ejected && !_restoringProfileMedia)
        {
            _profileMedia.SetFloppy(_session.SelectedProfileId, driveIndex, null, false);
        }

        StatusMessage = string.Empty;
        OnMachineTick();
        return ejected;
    }

    /// <summary>The Generic PC 386 with a CD-ROM attachment shows the CD card.</summary>
    public bool HasCdRom => _session.HasCdRom;

    [ObservableProperty]
    public partial string CdRomText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasCdRomMedia { get; private set; }

    public EmulatorCdRom? CdRom => _session.DescribeCdRom();

    /// <summary>The Generic PC 386 with an NE2000 shows the network card.</summary>
    public bool HasNetwork => _session.HasNetwork;

    /// <summary>"Allow network connections": lets this copy use its hub or SLIRP. Off for every new copy and build, never kept; only this box sets it (MCP only reads it).</summary>
    public bool NetworkConsent
    {
        get => _session.NetworkConsent;
        set
        {
            _session.NetworkConsent = value;
            OnMachineTick();
        }
    }

    /// <summary>The box is usable while the machine is on and its card has a hub or SLIRP.</summary>
    public bool CanAllowNetwork => _session.CanAllowNetwork;

    public EmulatorNetwork? Network => _session.DescribeNetwork();

    [ObservableProperty]
    public partial string NetworkText { get; set; } = string.Empty;

    public string? CdRomError => _cdRomError;

    public bool InsertCdRom(string filePath)
    {
        bool inserted = _session.InsertCdRom(filePath);
        if (inserted && !_restoringProfileMedia)
        {
            _profileMedia.SetCdRom(_session.SelectedProfileId, filePath);
        }

        _cdRomError = inserted ? null : DescribeError(_session.LastError, filePath);
        StatusMessage = _cdRomError ?? string.Empty;
        OnMachineTick();
        return inserted;
    }

    public bool EjectCdRom()
    {
        _ = _session.EjectCdRom();
        if (!_restoringProfileMedia)
        {
            _profileMedia.SetCdRom(_session.SelectedProfileId, null);
        }

        _cdRomError = null;
        StatusMessage = string.Empty;
        OnMachineTick();
        return true;
    }

    private string FormatNetworkText(EmulatorNetwork net)
    {
        string line = Loc.Format("Pc_NetText", net.BasePort.ToString("X", CultureInfo.InvariantCulture), net.Irq, net.MacAddress,
            net.Backend == "net-none" ? Loc.GetString("Pc_NetBackendNone") : net.Backend, net.TxFrames, net.RxFrames);
        if (net.Consent)
        {
            line += Environment.NewLine + Loc.GetString("Pc_NetConsentActive");
            if (net.Host is { } host)
            {
                line += Environment.NewLine + Loc.Format("Pc_NetHostText", host.OpenTcp, host.OpenUdp, host.TotalConnections, host.BytesOut, host.BytesIn, host.DeniedTotal);
            }
        }

        return net.RequestedBackend == net.Backend ? line : line + Environment.NewLine + Loc.Format("Pc_NetNotConnected", net.RequestedBackend);
    }

    public EmulatorHardDisk? HardDisk => _session.DescribeHardDisk();

    public string? HardDiskError => _hardDiskError;

    public bool InsertHardDisk(string filePath, bool writable)
    {
        bool inserted = _session.InsertHardDisk(filePath, writable);
        if (inserted && !_restoringProfileMedia)
        {
            _profileMedia.SetHardDisk(_session.SelectedProfileId, filePath, writable);
        }

        _hardDiskError = inserted ? null : DescribeError(_session.LastError, filePath);
        StatusMessage = _hardDiskError ?? string.Empty;
        if (inserted)
        {
            var warnings = _session.HardDiskGeometryWarnings;
            if (warnings.HasFlag(DiskGeometryWarning.ImageSize)) StatusMessage = Loc.GetString("Pc_DiskSizeWarning");
            if (warnings.HasFlag(DiskGeometryWarning.PartitionTable))
                StatusMessage = string.Join(Environment.NewLine, new[] { StatusMessage, Loc.GetString("Pc_DiskPartitionWarning") }.Where(s => s.Length > 0));
        }
        OnMachineTick();
        return inserted;
    }

    public bool EjectHardDisk()
    {
        _ = _session.EjectHardDisk();
        if (!_restoringProfileMedia)
        {
            _profileMedia.SetHardDisk(_session.SelectedProfileId, null, false);
        }

        _hardDiskError = null;
        StatusMessage = string.Empty;
        OnMachineTick();
        return true;
    }

    public override EmulatorRuntimeStatus GetStatus() => base.GetStatus() with { MountedDiskPath = _session.FloppyPath(0) };

    protected override void OnMachineTick()
    {
        // The base class can call this before the constructor above has finished.
        if (_session is null || !_initialized)
        {
            return;
        }

        RefreshState(forceAll: false);
    }

    private void RefreshState(bool forceAll)
    {
        CultureInfo currentCulture = CultureInfo.CurrentUICulture;
        if (!Equals(_lastCulture, currentCulture))
        {
            _lastCulture = currentCulture;
            forceAll = true;
        }

        // Live drive activity LEDs: lock-free volatile read, PropertyChanged fires only on state transitions.
        FloppyAActivity = _session.GetFloppyActivity(0);
        FloppyBActivity = _session.GetFloppyActivity(1);
        HardDiskActivity = _session.GetHardDiskActivity();

        // ActiveConfiguration / Refusal transitions (e.g. PowerOff / Reset) keep summary and editor synced.
        MachineConfiguration? activeConfig = _session.ActiveConfiguration;
        PcConfigurationRefusal? refusal = _session.ConfigurationRefusal;
        bool activeChanged = !ReferenceEquals(_lastActiveConfiguration, activeConfig);
        bool refusalChanged = !Equals(_lastRefusal, refusal);
        if (activeChanged || refusalChanged)
        {
            _lastActiveConfiguration = activeConfig;
            if (activeChanged)
            {
                OnPropertyChanged(nameof(ActiveConfiguration));
            }

            if (refusalChanged)
            {
                OnPropertyChanged(nameof(ConfigurationRefusal));
            }

            HardwareEditor.Rebuild();
            RebuildPcSummary();
        }

        // Floppy drives A: & B:
        string? floppyAPath = _session.FloppyPath(0);
        string? floppyBPath = _session.FloppyPath(1);
        bool floppyAWritable = _session.IsFloppyWritable(0);
        bool floppyBWritable = _session.IsFloppyWritable(1);
        bool floppyChanged = forceAll
            || !string.Equals(_lastFloppyAPath, floppyAPath, StringComparison.Ordinal)
            || !string.Equals(_lastFloppyBPath, floppyBPath, StringComparison.Ordinal);

        if (floppyChanged)
        {
            _lastFloppyAPath = floppyAPath;
            _lastFloppyBPath = floppyBPath;
            HasFloppyA = floppyAPath is not null;
            HasFloppyB = floppyBPath is not null;
            FloppyAText = floppyAPath is not null ? Path.GetFileName(floppyAPath) : Loc.GetString("Pc_NoDisk");
            FloppyBText = floppyBPath is not null ? Path.GetFileName(floppyBPath) : Loc.GetString("Pc_NoDisk");
            FloppyBadgeText = $"{(floppyAPath is not null ? Path.GetFileName(floppyAPath) : "—")} | {(floppyBPath is not null ? Path.GetFileName(floppyBPath) : "—")}";
        }

        bool floppyWritableChanged = false;
        if (forceAll || _lastFloppyAWritable != floppyAWritable)
        {
            floppyWritableChanged |= _lastFloppyAWritable != floppyAWritable;
            _lastFloppyAWritable = floppyAWritable;
            OnPropertyChanged(nameof(IsFloppyAWritable));
        }

        if (forceAll || _lastFloppyBWritable != floppyBWritable)
        {
            floppyWritableChanged |= _lastFloppyBWritable != floppyBWritable;
            _lastFloppyBWritable = floppyBWritable;
            OnPropertyChanged(nameof(IsFloppyBWritable));
        }

        if (floppyWritableChanged && _cachedExpansions is not null)
        {
            InvalidateExpansions();
        }

        // Hard disk C: & CD-ROM
        string? hardDiskPath = _session.HardDiskPath;
        bool hardDiskWritable = _session.IsHardDiskWritable;
        bool hasHardDisk = _session.HasHardDisk;
        bool hasXtIde = _session.HasXtIde;
        bool xtIdeRomAvailable = _session.XtIdeRomAvailable;
        string? cdPath = _session.CdPath;
        bool hasCdRom = _session.HasCdRom;

        bool massStorageChanged = forceAll
            || !string.Equals(_lastHardDiskPath, hardDiskPath, StringComparison.Ordinal)
            || _lastHasHardDisk != hasHardDisk
            || _lastHasXtIde != hasXtIde
            || !string.Equals(_lastCdPath, cdPath, StringComparison.Ordinal)
            || _lastHasCdRom != hasCdRom;

        if (forceAll || _lastHasHardDisk != hasHardDisk)
        {
            _lastHasHardDisk = hasHardDisk;
            OnPropertyChanged(nameof(HasHardDisk));
        }

        if (forceAll || _lastHasXtIde != hasXtIde)
        {
            _lastHasXtIde = hasXtIde;
            OnPropertyChanged(nameof(HasXtIde));
            OnPropertyChanged(nameof(CanToggleXtIde));
        }

        if (forceAll || _lastHardDiskWritable != hardDiskWritable)
        {
            _lastHardDiskWritable = hardDiskWritable;
            OnPropertyChanged(nameof(IsHardDiskWritable));
        }

        if (forceAll || _lastXtIdeRomAvailable != xtIdeRomAvailable || _lastHasXtIde != hasXtIde)
        {
            _lastXtIdeRomAvailable = xtIdeRomAvailable;
            XtIdeNoteText = hasXtIde && !xtIdeRomAvailable ? Loc.GetString("Pc_XtIdeRomMissing") : string.Empty;
        }

        if (forceAll || _lastHasCdRom != hasCdRom)
        {
            _lastHasCdRom = hasCdRom;
            OnPropertyChanged(nameof(HasCdRom));
        }

        if (massStorageChanged)
        {
            _lastHardDiskPath = hardDiskPath;
            _lastCdPath = cdPath;
            HasHardDiskMedia = hasHardDisk && hardDiskPath is not null;
            HardDiskText = hasHardDisk
                ? (hardDiskPath is not null ? Path.GetFileName(hardDiskPath) : Loc.GetString("Pc_NoDisk"))
                : Loc.GetString("Pc_NoHardDisk");

            HasCdRomMedia = hasCdRom && cdPath is not null;
            CdRomText = hasCdRom
                ? (cdPath is not null ? Path.GetFileName(cdPath) : Loc.GetString("Pc_NoCd"))
                : string.Empty;

            string controller = IsAt
                ? Loc.GetString("Pc_HddControllerBuiltIn")
                : hasXtIde ? Loc.GetString("Pc_HddControllerXtIde") : "—";
            string hddPart = HasHardDiskMedia ? Path.GetFileName(hardDiskPath!) : string.Empty;
            string cdPart = HasCdRomMedia ? $"CD: {Path.GetFileName(cdPath!)}" : string.Empty;
            MassStorageBadgeText = JoinNonEmpty(" · ", controller, hddPart, cdPart);
        }

        // Cassette deck
        bool hasCassette = _session.HasCassette;
        string? tapePath = _session.TapePath;
        if (forceAll || _lastHasCassette != hasCassette)
        {
            _lastHasCassette = hasCassette;
            OnPropertyChanged(nameof(HasCassette));
        }

        if (forceAll || _lastHasCassette != hasCassette || !string.Equals(_lastTapePath, tapePath, StringComparison.Ordinal))
        {
            _lastTapePath = tapePath;
            HasTapeInserted = tapePath is not null;
            TapePathText = tapePath is not null ? Path.GetFileName(tapePath) : Loc.GetString("Pc_NoTape");
            CassetteBadgeText = TapePathText;
        }

        // Machine refusal / CPU halted note
        bool isHalted = _session.IsHalted;
        if (forceAll || refusalChanged || _lastIsHalted != isHalted)
        {
            _lastRefusal = refusal;
            _lastIsHalted = isHalted;
            MachineNoteText = DescribeRefusal() ?? (isHalted ? Loc.GetString("Pc_Halted") : string.Empty);
        }

        // Host folder status & consent flags
        string hostFolderStatus = _session.HostFolderStatus;
        bool hostFolderConsent = _session.HostFolderConsent;
        bool hostFolderStatusChanged = forceAll || !string.Equals(_lastHostFolderStatus, hostFolderStatus, StringComparison.Ordinal);
        bool hostFolderConsentChanged = forceAll || _lastHostFolderConsent != hostFolderConsent;
        if (hostFolderStatusChanged)
        {
            bool wasShowing = _lastHostFolderStatus != PcEmulatorSession.HostFolderNone && _lastHostFolderStatus.Length > 0;
            bool nowShowing = hostFolderStatus != PcEmulatorSession.HostFolderNone;
            _lastHostFolderStatus = hostFolderStatus;
            if (forceAll || wasShowing != nowShowing)
            {
                OnPropertyChanged(nameof(ShowsHostFolder));
            }

            OnPropertyChanged(nameof(HostFolderStatus));
            OnPropertyChanged(nameof(HostFolderStatusText));
        }

        if (hostFolderConsentChanged)
        {
            _lastHostFolderConsent = hostFolderConsent;
            OnPropertyChanged(nameof(HostFolderConsent));
        }

        // Network / COM1 / COM2 / LPT1 flags
        bool hasNetwork = _session.HasNetwork;
        bool networkConsent = _session.NetworkConsent;
        bool canAllowNetwork = _session.CanAllowNetwork;
        bool hasCom1 = _session.HasCom1;
        bool hasCom2 = _session.HasCom2;
        bool hasSerialMouse = _session.HasSerialMouse;
        bool hasSerialCable = _session.HasSerialCable;
        bool hasPs2Mouse = _session.HasPs2Mouse;
        bool hasVirtMouse = _session.HasVirtMouse;
        bool hasLptPrinter = _session.HasLptPrinter;
        string? printerFile = _session.PrinterOutputFile;

        bool networkFlagsChanged = forceAll || _lastHasNetwork != hasNetwork || _lastNetworkConsent != networkConsent || _lastCanAllowNetwork != canAllowNetwork;
        bool serialFlagsChanged = forceAll || _lastHasCom1 != hasCom1 || _lastHasCom2 != hasCom2 || _lastHasSerialMouse != hasSerialMouse || _lastHasSerialCable != hasSerialCable;
        bool printerFlagsChanged = forceAll || _lastHasLptPrinter != hasLptPrinter || !string.Equals(_lastPrinterOutputFile, printerFile, StringComparison.Ordinal);

        if (forceAll || _lastHasNetwork != hasNetwork)
        {
            _lastHasNetwork = hasNetwork;
            OnPropertyChanged(nameof(HasNetwork));
        }

        if (forceAll || _lastNetworkConsent != networkConsent)
        {
            _lastNetworkConsent = networkConsent;
            OnPropertyChanged(nameof(NetworkConsent));
        }

        if (forceAll || _lastCanAllowNetwork != canAllowNetwork)
        {
            _lastCanAllowNetwork = canAllowNetwork;
            OnPropertyChanged(nameof(CanAllowNetwork));
        }

        if (forceAll || _lastHasSerialMouse != hasSerialMouse || _lastHasPs2Mouse != hasPs2Mouse || _lastHasVirtMouse != hasVirtMouse)
        {
            if (forceAll || _lastHasSerialMouse != hasSerialMouse)
            {
                OnPropertyChanged(nameof(HasSerialMouse));
            }

            if (forceAll || _lastHasPs2Mouse != hasPs2Mouse)
            {
                OnPropertyChanged(nameof(HasPs2Mouse));
            }

            if (forceAll || _lastHasVirtMouse != hasVirtMouse)
            {
                OnPropertyChanged(nameof(HasVirtMouse));
                OnPropertyChanged(nameof(HostMouseUsesAbsolute));
            }

            OnPropertyChanged(nameof(HostMouseActive));
        }

        if (serialFlagsChanged)
        {
            if (forceAll || _lastHasCom1 != hasCom1)
            {
                OnPropertyChanged(nameof(HasCom1));
            }

            if (forceAll || _lastHasCom2 != hasCom2)
            {
                OnPropertyChanged(nameof(HasCom2));
            }

            if (forceAll || _lastHasCom1 != hasCom1 || _lastHasCom2 != hasCom2)
            {
                OnPropertyChanged(nameof(HasAnyCom));
            }

            if (forceAll || _lastHasSerialCable != hasSerialCable)
            {
                OnPropertyChanged(nameof(HasSerialCable));
            }

            OnPropertyChanged(nameof(IsSerialCableBlockedByMouse));
            OnPropertyChanged(nameof(IsSerialCableOnCom2WithMouse));
            OnPropertyChanged(nameof(SerialSectionHeader));
            Serial.Refresh();
        }

        _lastHasCom1 = hasCom1;
        _lastHasCom2 = hasCom2;
        _lastHasSerialMouse = hasSerialMouse;
        _lastHasSerialCable = hasSerialCable;
        _lastHasPs2Mouse = hasPs2Mouse;
        _lastHasVirtMouse = hasVirtMouse;
        _lastHasLptPrinter = hasLptPrinter;
        if (forceAll || !string.Equals(_lastPrinterOutputFile, printerFile, StringComparison.Ordinal))
        {
            _lastPrinterOutputFile = printerFile;
            OnPropertyChanged(nameof(PrinterOutputFile));
            OnPropertyChanged(nameof(PrinterOutputFileText));
        }

        // Lazy refresh for inactive tabs
        if (ActiveSideTabIndex == 0 || forceAll)
        {
            RefreshMediaTabLazy(forceAll || hostFolderStatusChanged || hostFolderConsentChanged);
        }

        if (ActiveSideTabIndex == 2 || forceAll)
        {
            RefreshPortsTabLazy(forceAll || networkFlagsChanged || serialFlagsChanged || printerFlagsChanged);
        }
        else if (networkFlagsChanged || serialFlagsChanged || printerFlagsChanged)
        {
            UpdatePortsNetworkBadge();
        }
    }

    private void RefreshMediaTabLazy(bool force)
    {
        if (ShowsHostFolder)
        {
            string? error = _session.HostFolderError;
            IReadOnlyList<string> conflicts = _session.HostFolderConflicts;
            IReadOnlyDictionary<string, string> folders = _session.HostFolders;

            if (force
                || !string.Equals(_lastHostFolderError, error, StringComparison.Ordinal)
                || _lastHostFolderConflictCount != conflicts.Count
                || _lastHostFolderCount != folders.Count)
            {
                _lastHostFolderError = error;
                _lastHostFolderConflictCount = conflicts.Count;
                _lastHostFolderCount = folders.Count;
                HasHostFolderErrors = !string.IsNullOrWhiteSpace(error);
                HasHostFolderConflicts = conflicts.Count > 0;
                HostFoldersSummaryText = folders.Count == 0
                    ? string.Empty
                    : Loc.Format("Pc_HostFolder_Paths", string.Join(", ", folders.Select(kv => $"{kv.Key}: {Path.GetFileName(kv.Value)}")));
                HostFolderBadgeText = conflicts.Count > 0
                    ? $"{folders.Count} · {Loc.Format("Pc_HostFolder_ConflictsCount", conflicts.Count)}"
                    : $"{folders.Count} · {HostFolderStatusText}";
            }
        }
        else if (force || _lastHostFolderCount != 0 || _lastHostFolderConflictCount != 0 || _lastHostFolderError is not null)
        {
            _lastHostFolderError = null;
            _lastHostFolderConflictCount = 0;
            _lastHostFolderCount = 0;
            HasHostFolderErrors = false;
            HasHostFolderConflicts = false;
            HostFoldersSummaryText = string.Empty;
            HostFolderBadgeText = string.Empty;
        }

        IReadOnlyList<string> problems = _session.ConfiguredMediaProblems;
        if (force || _lastConfiguredProblemsCount != problems.Count)
        {
            _lastConfiguredProblemsCount = problems.Count;
            ConfiguredMediaProblemsText = problems.Count == 0 ? string.Empty : string.Join(Environment.NewLine, problems);
        }
    }

    private void RefreshPortsTabLazy(bool force)
    {
        if (_session.HasNetwork)
        {
            if (_session.DescribeNetwork() is { } net)
            {
                NetworkCountersSnapshot snapshot = NetworkCountersSnapshot.From(net);
                if (force || !_lastNetSnapshot.Equals(snapshot))
                {
                    _lastNetSnapshot = snapshot;
                    NetworkText = FormatNetworkText(net);
                }
            }
            else if (force || NetworkText.Length > 0)
            {
                _lastNetSnapshot = default;
                NetworkText = string.Empty;
            }
        }
        else if (force || NetworkText.Length > 0)
        {
            _lastNetSnapshot = default;
            NetworkText = string.Empty;
        }

        if (_session.HasSerialCable)
        {
            Serial.Refresh();
        }

        if (_session.HasLptPrinter)
        {
            PcPrinterPanel.Refresh();
        }

        UpdatePortsNetworkBadge();
    }

    private void UpdatePortsNetworkBadge()
    {
        List<string> parts = [];
        if (_session.HasNetwork)
        {
            parts.Add(_session.NetworkConsent ? "NE2000 ON" : "NE2000");
        }

        if (_session.HasCom1)
        {
            parts.Add(_session.HasSerialMouse && !_session.SerialMouseOnCom2 ? "COM1 Mouse" : "COM1");
        }

        if (_session.HasCom2)
        {
            parts.Add(_session.HasSerialMouse && _session.SerialMouseOnCom2 ? "COM2 Mouse" : "COM2");
        }

        if (_session.HasLptPrinter)
        {
            parts.Add("LPT1");
        }

        PortsNetworkBadgeText = string.Join(" · ", parts);
    }

    private void RebuildPcSummary()
    {
        MachineConfiguration config = _session.Configuration;
        ConfigurationValidation validation = new ConfigurationValidator(Catalog).Validate(config);
        IReadOnlyList<SwitchSummaryItem> switches = SwitchesDescriber.Describe(config);
        PcHardwareSummary summary = PcHardwareSummary.Build(
            Catalog,
            config,
            validation,
            Loc.GetString,
            ResetPending,
            IsPoweredOn,
            switches);
        PcSummary = summary;
        BoardSummaryText = $"{summary.BoardName} · {summary.MemoryAndClock}";
        string hddSuffix = IsAt
            ? Loc.GetString("Pc_HddControllerBuiltIn")
            : _session.HasXtIde ? Loc.GetString("Pc_HddControllerXtIde") : string.Empty;
        HardwareBadgeText = JoinNonEmpty(" · ", summary.CompactBadge, hddSuffix);
    }

    private static string JoinNonEmpty(string separator, params string[] parts) =>
        string.Join(separator, parts.Where(static p => !string.IsNullOrWhiteSpace(p)));

    // A setup with EGA, XT-IDE or sound cards has no state snapshot yet: the status line says so, for a quick save or a file.
    protected override bool TryReportStateFailure(StateOperation operation, Exception exception, string filePath)
    {
        if (exception is NotSupportedException)
        {
            StatusMessage = Loc.GetString("Emulator_StateUnsupportedStatus");
            return true;
        }

        return base.TryReportStateFailure(operation, exception, filePath);
    }

    private static readonly Dictionary<string, string> GapKeys = new(StringComparer.Ordinal)
    {
        [PcMappingGaps.Clock] = "Pc_Gap_clock",
        [PcMappingGaps.Mcga] = "Pc_Gap_mcga",
        [PcMappingGaps.Fdc720] = "Pc_Gap_fdc-720k",
        [PcMappingGaps.FdcAtCompatible] = "Pc_Gap_fdc-at-compatible",
        [PcMappingGaps.Coprocessor] = "Pc_Gap_coprocessor",
        [PcMappingGaps.AtPeripherals] = "Pc_Gap_at-peripherals",
        [PcMappingGaps.Network] = "Pc_Gap_network",
        [PcMappingGaps.CdRom] = "Pc_Gap_cdrom",
        [PcMappingGaps.HardDiskFolder] = "Pc_Gap_hdd-folder",
        [PcMappingGaps.Jumpers] = "Pc_Gap_jumpers",
        [PcMappingGaps.Bios] = "Pc_Gap_bios",
    };

    /// <summary>Why the stored configuration was refused at start, in the user's language; null when it was not refused.</summary>
    private string? DescribeRefusal() => _session.ConfigurationRefusal switch
    {
        { Key: PcEmulatorSession.ErrorConfigInvalid } refusal => Loc.Format("Pc_Error_ConfigInvalid", string.Join(", ", refusal.Items)),
        { } refusal => Loc.Format("Pc_Error_ConfigUnsupported", string.Join(", ", refusal.Items.Select(gap => GapKeys.TryGetValue(gap, out string? key) ? Loc.GetString(key) : gap))),
        _ => null,
    };

    // Error text for the screen: a session error is a resource key, a file error or an in-use message is shown as it is.
    private string DescribeError(string? error, string path) => error switch
    {
        PcEmulatorSession.ErrorNoMachine => Loc.Format("Pc_RomMissing", _session.BiosLocation),
        PcEmulatorSession.ErrorConfigInvalid or PcEmulatorSession.ErrorConfigUnsupported => DescribeRefusal() ?? string.Empty,
        PcEmulatorSession.ErrorNoVgaBios => Loc.Format("Pc_RomMissing", PcEmulatorSession.VgaBiosLocation),
        PcEmulatorSession.ErrorNoHardDisk => Loc.GetString("Pc_Error_NoHardDisk"),
        PcEmulatorSession.ErrorNoCdRom => Loc.GetString("Pc_Error_NoCdRom"),
        PcEmulatorSession.ErrorCdFileMissing => Loc.GetString("Pc_Error_CdFileMissing"),
        PcEmulatorSession.ErrorReadOnlyFile => Loc.GetString("Pc_Error_ReadOnlyFile"),
        PcEmulatorSession.ErrorNoCassette => Loc.GetString("Pc_Error_NoCassette"),
        _ => MediaInUseException.Describe(error, path, Loc),
    };

    [RelayCommand]
    private void InsertFloppyA() => PickFile(path => InsertDisk(path, 0));

    [RelayCommand]
    private void DropFloppyA(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            _ = InsertDisk(path, 0);
        }
    }

    [RelayCommand]
    private void EjectFloppyA() => _ = EjectDisk(0);

    [RelayCommand]
    private void InsertFloppyB() => PickFile(path => InsertDisk(path, 1));

    [RelayCommand]
    private void DropFloppyB(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            _ = InsertDisk(path, 1);
        }
    }

    [RelayCommand]
    private void EjectFloppyB() => _ = EjectDisk(1);

    [RelayCommand]
    private void PickHardDisk() => PickFile(path => InsertHardDisk(path, IsHardDiskWritable));

    [RelayCommand]
    private void DropHardDisk(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            _ = InsertHardDisk(path, IsHardDiskWritable);
        }
    }

    [RelayCommand]
    private void EjectHardDiskImage() => _ = EjectHardDisk();

    [RelayCommand]
    private void PickCdRom() => PickFile(path => InsertCdRom(path), "Pc_CdFilter");

    [RelayCommand]
    private void DropCdRom(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            _ = InsertCdRom(path);
        }
    }

    [RelayCommand]
    private void EjectCdRomImage() => _ = EjectCdRom();

    [RelayCommand]
    private void LoadTapeFile() => PickFile(path => _ = LoadTape(path), "Pc_TapeFilter");

    public IRelayCommand<string?> TapeControlCommand => ExecuteTapeControlCommand;

    [RelayCommand]
    private void ExecuteTapeControl(string? action)
    {
        if (!string.IsNullOrWhiteSpace(action))
        {
            _ = TapeControl(action);
        }
    }

    [RelayCommand]
    private void ApplyConfiguration() => HardwareEditor.ApplyCommand.Execute(null);

    [RelayCommand]
    private void RevertConfiguration() => HardwareEditor.RevertCommand.Execute(null);

    [RelayCommand]
    private void OpenInConfigurator()
    {
        if (_navigationService is null || _moduleCatalog is null)
        {
            return;
        }

        IReadOnlyList<ModuleNavigationDescriptor>? homeNav = _moduleCatalog.GetModule("home")?.GetNavigationItems();
        Type? homeType = homeNav is { Count: > 0 } ? homeNav[0].ViewModelType : null;
        if (homeType is null)
        {
            return;
        }

        string machineKey = string.IsNullOrEmpty(CopySuffix)
            ? MachineId
            : $"{MachineId}-{CopySuffix.TrimStart(' ', '#')}";
        _ = _navigationService.NavigateToAsync(homeType, new HomeTabNavigationRequest("configurator", machineKey));
    }

    private void PickFile(Action<string> insert, string filterKey = "Pc_DiskFilter")
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString(filterKey) };
        if (FileDialogs.Show(dialog))
        {
            insert(dialog.FileName);
        }
    }

    private readonly record struct NetworkCountersSnapshot(
        string Backend,
        string RequestedBackend,
        bool Consent,
        long TxFrames,
        long RxFrames,
        long DroppedRxFrames,
        long OpenTcp,
        long OpenUdp,
        long TotalConnections,
        long BytesOut,
        long BytesIn,
        long DeniedTotal)
    {
        public static NetworkCountersSnapshot From(EmulatorNetwork net) => new(
            net.Backend,
            net.RequestedBackend,
            net.Consent,
            net.TxFrames,
            net.RxFrames,
            net.DroppedRxFrames,
            net.Host?.OpenTcp ?? 0,
            net.Host?.OpenUdp ?? 0,
            net.Host?.TotalConnections ?? 0,
            net.Host?.BytesOut ?? 0,
            net.Host?.BytesIn ?? 0,
            net.Host?.DeniedTotal ?? 0);
    }
}
