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
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Modules.Pc;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>IBM PC/XT screen: the shared raster machine screen plus profile, floppy drives, XT-IDE hard disk and cards.</summary>
public sealed partial class PcViewModel : RasterMachineViewModel, IEmulatorExpansionController, IEmulatorCopyExpansions, IEmulatorHardDiskController,
    IEmulatorJoystickController, IConsoleKeyHandler, IEmulatorSerialHost, IEmulatorPointerInput, IEmulatorPrinterController, IEmulatorPrinterNotifications,
    IEmulatorPrinterFileOutput, IEmulatorFirstUseMedia, IEmulatorConfigurationController, IEmulatorHostFolderStatus, IEmulatorCdRomController, IEmulatorNetworkStatus
{
    private static readonly IReadOnlyList<int> JoystickPortList = [1];
    private static readonly IReadOnlyList<int> NoJoystickPorts = [];

    private readonly PcEmulatorSession _session;
    private readonly ExpansionSet<PcViewModel> _expansions;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly PcProfileMediaStore _profileMedia;
    private string? _hardDiskError;
    private string? _cdRomError;
    private string _lastProfileId;
    private bool _restoringProfileMedia;

    /// <summary>Scan code of the key held down on the screen (0 when none); released with the key or when the screen loses focus.</summary>
    private byte _heldScanCode;

    /// <summary>The serial port panel: COM1's cable (the link's peripherals: terminal, file, modem, BBS).</summary>
    public SerialPortViewModel Serial { get; }

    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    public PcViewModel(PcEmulatorSession session, IUserSettingsService userSettingsService, ILocalizationService localizationService,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null, PcProfileMediaStore? profileMedia = null)
        : base(session, userSettingsService, localizationService, PcExpansions.MachineId, "Nav_Pc", "0000")
    {
        _session = session;
        _profileMedia = profileMedia ?? new PcProfileMediaStore();
        _lastProfileId = session.SelectedProfileId;
        session.ImageRoot = ImageLibrary.Discover().RootDirectory;
        _settings = userSettingsService;
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localizationService, () => _session.HasCom1);
        _expansions = new(this, PcExpansions.All, localizationService, () => OnPropertyChanged(nameof(Expansions)), () => Reset());
        _audioPlayer = new WinMmPcmPlayer(_session.ReadAudioSamples, PcEmulatorSession.AudioSampleRate, "PC-Audio");
        _settings.SettingsChanged += OnUserSettingsChanged;
        session.ConfigurationChanged += OnSessionConfigurationChanged;
        SyncAudioFromSettings(_settings.Current);
        if (!session.HasBios)
        {
            StatusMessage = Loc.Format("Pc_RomMissing", session.BiosLocation);
        }

        OnMachineTick();
    }

    protected override IWavRecordingSession? WavSession => _session;

    public ConfigurationCatalog Catalog => PcEmulatorSession.Catalog;

    public MachineConfiguration Configuration => _session.Configuration;

    public MachineConfiguration? ActiveConfiguration => _session.ActiveConfiguration;

    /// <summary>Stores the configuration; the machine takes it at the next power-on or reset. False for a board the PC catalog does not have.</summary>
    public bool SetConfiguration(MachineConfiguration configuration)
    {
        bool stored = _session.SetConfiguration(configuration);
        OnMachineTick(); // the devices the configuration provides show in the expansions
        return stored;
    }

    /// <summary>Why the last start from the stored configuration was refused, in the user's language; null when it was not.</summary>
    public string? ConfigurationRefusal => DescribeRefusal();

    private void OnSessionConfigurationChanged(object? sender, EventArgs e)
    {
        if (!_restoringProfileMedia && !string.Equals(_lastProfileId, _session.SelectedProfileId, StringComparison.OrdinalIgnoreCase))
        {
            _lastProfileId = _session.SelectedProfileId;
            _ = RestoreSavedHardDisk();
        }

        OnPropertyChanged(nameof(Configuration));
        OnMachineTick();
    }

    protected override void StartAudio() => _audioPlayer.Start();

    protected override void StopAudio() => _audioPlayer.Stop();

    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    /// <summary>Function keys F1–F10 go to the XT keyboard as make/break codes; other keys keep the text path.</summary>
    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        byte scanCode = PcKeyboardMap.ScanCode(key);
        if (scanCode == 0) return false;
        if (_heldScanCode == scanCode) return true; // autorepeat systemu: ten sam klawisz jest już wciśnięty
        ReleaseKeys();
        _heldScanCode = scanCode;
        _ = _session.SetKey(scanCode, down: true);
        return true;
    }

    public void HandleKeyUp(Key key)
    {
        byte scanCode = PcKeyboardMap.ScanCode(key);
        if (scanCode == 0 || _heldScanCode != scanCode) return;
        ReleaseKeys();
    }

    public void ReleaseKeys()
    {
        if (_heldScanCode == 0) return;
        _ = _session.SetKey(_heldScanCode, down: false);
        _heldScanCode = 0;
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

    /// <summary>The IBM PC/AT 5170 profile: its WD1003 and EGA are on the board, and most XT cards are not offered.</summary>
    public bool IsAt => _session.IsAt;

    /// <summary>
    /// First use of a new copy: a hard disk C: from the machine's image folder when the profile has a controller, else a boot floppy in A:
    /// (see <see cref="PcEmulatorSession.MountDefaultHardDisk"/>, <see cref="PcEmulatorSession.MountDefaultFloppy"/>; folders in <c>docs/emulation/pc-default-media.md</c>).
    /// </summary>
    public void MountFirstUseMedia()
    {
        string directory = ImageLibrary.Discover().MachineDirectory(_session.ImageFolderKey);
        if (!RestoreSavedHardDisk())
        {
            _ = _session.MountDefaultHardDisk(directory);
        }
        _ = _session.MountDefaultFloppy(directory);
        _ = _session.MountDefaultCdRom(directory);
    }

    private bool RestoreSavedHardDisk()
    {
        if (_restoringProfileMedia || _profileMedia.GetHardDisk(_session.SelectedProfileId) is not { } saved || !File.Exists(saved.HardDiskPath))
        {
            return false;
        }

        _restoringProfileMedia = true;
        try
        {
            if (!_session.HasHardDisk && !_session.IsAt)
            {
                _ = SetExpansionAttached(CardIds.Hdc, true);
            }

            if (!_session.HasHardDisk)
            {
                return false;
            }

            return _session.InsertHardDisk(saved.HardDiskPath, saved.Writable)
                || (saved.Writable && _session.InsertHardDisk(saved.HardDiskPath, writable: false));
        }
        finally
        {
            _restoringProfileMedia = false;
        }
    }

    public bool HasAdLib => _session.HasAdLib;

    public bool HasSoundBlaster => _session.HasSoundBlaster;

    public bool HasCovox => _session.HasCovox;

    public bool HasGameJoystick => _session.HasGameJoystick;

    public bool HasCom1 => _session.HasCom1;

    public bool HasSerialMouse => _session.HasSerialMouse;

    public bool HasLptPrinter => _session.HasLptPrinter;

    public bool HasCassette => _session.HasCassette;

    // ExpansionSet resets the machine after these (ResetsMachine: true).
    public bool SetCom1(bool fitted)
    {
        return _session.SetCom1(fitted);
    }

    public bool SetSerialMouse(bool fitted) => _session.SetSerialMouse(fitted);

    public bool SetLptPrinter(bool fitted)
    {
        return _session.SetLptPrinter(fitted);
    }

    public bool SetCassette(bool fitted)
    {
        return _session.SetCassette(fitted);
    }

    /// <summary>Host mouse for the Microsoft mouse on COM1 (MCP set_mouse); false when it is not fitted.</summary>
    public bool SetMouse(int deltaX, int deltaY, bool leftButton) => _session.MoveMouse(deltaX, deltaY, leftButton);

    /// <summary>The IBM PC has no light pen.</summary>
    public bool SetLightPen(int x, int y, bool pressed) => false;

    public PrinterStatus? PrinterStatus => _session.PrinterStatus;

    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);

    public void ClearPrintout() => _session.ClearPrintout();

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();

    public byte[] RawPrintout() => _session.RawPrintout();

    public string? PrinterOutputFile => _session.PrinterOutputFile;

    public void SetPrinterOutputFile(string? filePath) => _session.SetPrinterOutputFile(filePath);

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
    public bool SetAdLib(bool fitted)
    {
        return _session.SetAdLib(fitted);
    }

    public bool SetSoundBlaster(bool fitted)
    {
        return _session.SetSoundBlaster(fitted);
    }

    public bool SetCovox(bool fitted)
    {
        return _session.SetCovox(fitted);
    }

    public bool SetGameJoystick(bool fitted)
    {
        return _session.SetGameJoystick(fitted);
    }

    private void OnUserSettingsChanged(object? sender, UserSettings settings) => SyncAudioFromSettings(settings);

    private void SyncAudioFromSettings(UserSettings settings) =>
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    protected override void OnDisposing()
    {
        base.OnDisposing();
        _ = _session.StopWavRecording();
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnUserSettingsChanged;
        _session.ConfigurationChanged -= OnSessionConfigurationChanged;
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
            _ = _session.SetHardDiskWritable(value);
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

    /// <summary>The Generic PC 386 with a CD-ROM attachment shows the CD card.</summary>
    public bool HasCdRom => _session.HasCdRom;

    [ObservableProperty]
    public partial string CdRomText { get; set; } = string.Empty;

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
        _cdRomError = inserted ? null : DescribeError(_session.LastError, filePath);
        StatusMessage = _cdRomError ?? string.Empty;
        OnMachineTick();
        return inserted;
    }

    public bool EjectCdRom()
    {
        _ = _session.EjectCdRom();
        _cdRomError = null;
        StatusMessage = string.Empty;
        OnMachineTick();
        return true;
    }

    private string DescribeNetworkText()
    {
        if (_session.DescribeNetwork() is not { } net)
        {
            return string.Empty;
        }

        string line = Loc.Format("Pc_NetText", net.BasePort.ToString("X", System.Globalization.CultureInfo.InvariantCulture), net.Irq, net.MacAddress,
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
        if (_session is null)
        {
            return;
        }

        FloppyAText = FloppyLabel(0);
        FloppyBText = FloppyLabel(1);
        HardDiskText = _session.DescribeHardDisk() is { } disk
            ? disk.ImageName ?? Loc.GetString("Pc_NoDisk")
            : Loc.GetString("Pc_NoHardDisk");
        CdRomText = _session.DescribeCdRom() is { } cd ? cd.ImageName ?? Loc.GetString("Pc_NoCd") : string.Empty;
        OnPropertyChanged(nameof(HasCdRom));
        NetworkText = DescribeNetworkText();
        OnPropertyChanged(nameof(HasNetwork));
        OnPropertyChanged(nameof(NetworkConsent));
        OnPropertyChanged(nameof(CanAllowNetwork));
        XtIdeNoteText = _session.HasXtIde && !_session.XtIdeRomAvailable ? Loc.GetString("Pc_XtIdeRomMissing") : string.Empty;
        MachineNoteText = DescribeRefusal() ?? (_session.IsHalted ? Loc.GetString("Pc_Halted") : string.Empty);
        OnPropertyChanged(nameof(IsFloppyAWritable));
        OnPropertyChanged(nameof(IsFloppyBWritable));
        OnPropertyChanged(nameof(IsHardDiskWritable));
        OnPropertyChanged(nameof(HasXtIde));
        OnPropertyChanged(nameof(HostFolderConsent));
        OnPropertyChanged(nameof(ShowsHostFolder));
        OnPropertyChanged(nameof(HostFolderStatusText));
        OnPropertyChanged(nameof(Expansions));
    }

    private string FloppyLabel(int driveIndex) =>
        _session.FloppyPath(driveIndex) is { } path ? Path.GetFileName(path) : Loc.GetString("Pc_NoDisk");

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
    private void EjectFloppyA() => _ = EjectDisk(0);

    [RelayCommand]
    private void InsertFloppyB() => PickFile(path => InsertDisk(path, 1));

    [RelayCommand]
    private void EjectFloppyB() => _ = EjectDisk(1);

    [RelayCommand]
    private void PickHardDisk() => PickFile(path => InsertHardDisk(path, IsHardDiskWritable));

    [RelayCommand]
    private void EjectHardDiskImage() => _ = EjectHardDisk();

    [RelayCommand]
    private void PickCdRom() => PickFile(path => InsertCdRom(path), "Pc_CdFilter");

    [RelayCommand]
    private void EjectCdRomImage() => _ = EjectCdRom();

    private void PickFile(Action<string> insert, string filterKey = "Pc_DiskFilter")
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString(filterKey) };
        if (FileDialogs.Show(dialog))
        {
            insert(dialog.FileName);
        }
    }
}
