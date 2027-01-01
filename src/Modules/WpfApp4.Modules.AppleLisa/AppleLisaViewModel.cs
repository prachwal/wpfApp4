using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.AppleLisa.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.AppleLisa;

public sealed partial class AppleLisaViewModel : ProfileConfiguredRasterMachineViewModel, IConsoleKeyHandler, IEmulatorSerialHost,
    IEmulatorPointerInput, IEmulatorPointerPosition, IHostMouseSink, IEmulatorDiskDrives, IEmulatorHardDiskController, IEmulatorPortsController
{
    private readonly AppleLisaEmulatorSession _session;
    private bool _leftButton;
    private double _hostX, _hostY; // the host pointer in guest pixels, kept from the entry point and the motion since
    private bool _hostSynced;      // false after a relative move elsewhere (MCP set_mouse): the ROM cursor is read back first
    private string? _attemptedDiskPath; // the file the user last tried, so "in use" can name it
    private string? _attemptedHardDiskPath;
    private readonly WinMmPcmPlayer _audioPlayer;
    private readonly Dictionary<Key, byte> _pressedHostKeys = [];
    private readonly Dictionary<byte, int> _pressedKeyCodeCounts = [];
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("serial-a", "Serial A", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "DB-25 RS-232 (Zilog 8530 Port A)"),
        new("serial-b", "Serial B", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "DB-25 RS-232 (Zilog 8530 Port B)"),
        new("parallel", "Parallel (ProFile)", MachinePortKind.Parallel, MachinePortGroup.SerialParallel, "DB-25 Parallel / ProFile Hard Disk"),
        new("floppy", "Floppy", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "Internal Sony 400K / Twiggy Floppy"),
        new("keyboard-mouse", "Keyboard / Mouse", MachinePortKind.Keyboard, MachinePortGroup.GameControllers, "TRS Keyboard + DE-9 Quadrature Mouse")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion Slots", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "3x Lisa Card Cage Expansion Slots")
    ];
    public AppleLisaViewModel(AppleLisaEmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, "applelisa", "Nav_AppleLisa", "FFFFFF", fullscreenService)
    {
        _session = session;
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => true);
        _audioPlayer = new WinMmPcmPlayer(session.ReadSamples, session.SampleRate, "AppleLisa-Audio");
        settings.SettingsChanged += (_, current) => _audioPlayer.UpdateSettings(current.AudioDeviceId, current.AudioVolumePercent, current.AudioMuted);
        _audioPlayer.UpdateSettings(settings.Current.AudioDeviceId, settings.Current.AudioVolumePercent, settings.Current.AudioMuted);
    }
    public override string StateFileExtension => ".lisastate";
    public override string InputLabel => Loc.GetString("AppleLisa_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    public string FirmwareStatus => _session.HasRom ? Loc.GetString("AppleLisa_RomReady") : Loc.GetString("AppleLisa_RomMissing");
    protected override bool CanStepFrame => _session.HasRom;

    /// <summary>The host pointer drives the boot ROM's own cursor: the ROM keeps it in low RAM, so it can be read back.</summary>
    public bool HostMouseActive => IsPoweredOn && _session.HasRom;
    public bool HostMouseHidesCursor => _session.HasRom;

    /// <summary>The pointer entered the picture: the ROM's cursor is brought to the same pixel (not with a button held, that would drag).</summary>
    public void HostMouseSync(double x, double y)
    {
        _hostX = Math.Clamp(x, 0, _session.FrameWidth - 1); _hostY = Math.Clamp(y, 0, _session.FrameHeight - 1);
        _hostSynced = true;
        if (!_leftButton && !_session.IsRelativePointerMode)
            _ = _session.FollowPointer((int)Math.Round(_hostX), (int)Math.Round(_hostY));
    }

    /// <summary>
    /// The ROM scales mouse counts (1.5x horizontally when it takes its fast branch), so counts would make the guest cursor
    /// drift away from the host pointer. The position is therefore accumulated here and the ROM's cursor is steered to it
    /// while the ROM is running; once an OS takes over and stops updating $486/$488, relative deltas go straight to COPS.
    /// </summary>
    public void HostMouseMove(double deltaX, double deltaY)
    {
        if (_session.IsRelativePointerMode)
        {
            _ = _session.QueueRelativeMouse(deltaX, deltaY);
            return;
        }
        if (!_hostSynced && _session.GetPointerPosition() is { Valid: true } start) { _hostX = start.X; _hostY = start.Y; _hostSynced = true; }
        _hostX = Math.Clamp(_hostX + deltaX, 0, _session.FrameWidth - 1); _hostY = Math.Clamp(_hostY + deltaY, 0, _session.FrameHeight - 1);
        _ = _session.FollowPointer((int)Math.Round(_hostX), (int)Math.Round(_hostY));
    }

    public void HostMouseButtons(bool left, bool right) { _leftButton = left; _ = _session.SetPointerButton(left); }

    /// <summary>MCP <c>set_mouse</c>: relative motion in COPS counts (see the session) and the button, held until the next call.</summary>
    public bool SetMouse(int deltaX, int deltaY, bool leftButton)
    {
        _leftButton = leftButton;
        _hostSynced = false; // the counts move the cursor behind the host pointer's back
        return IsPoweredOn && _session.SetMouse(deltaX, deltaY, leftButton);
    }

    public bool SetLightPen(int x, int y, bool pressed) => false;
    public EmulatorPointerPosition GetPointerPosition() => _session.GetPointerPosition();
    public bool MovePointerTo(int x, int y, bool leftButton) { _leftButton = leftButton; return IsPoweredOn && _session.MovePointerTo(x, y, leftButton); }

    /// <summary>The one Sony 400K drive: the file in it, its unsaved writes and why the last insert, save or eject failed.</summary>
    public bool IsDiskInserted => _session.MountedDiskPath is not null;
    public bool IsDiskUnsaved => _session.DiskDrives[0].UnsavedChanges;
    public string DiskName => _session.MountedDiskPath is { } path
        ? Path.GetFileName(path) + (_session.DiskDrives[0].UnsavedChanges ? Loc.GetString("AppleLisa_Unsaved") : string.Empty)
        : Loc.GetString("AppleLisa_NoDisk");
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => _session.DiskDrives;
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _attemptedDiskPath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, Loc)
        : _session.LastError;
    public EmulatorHardDisk? HardDisk => _session.HardDisk;
    public bool IsHardDiskInserted => _session.HardDisk?.IsConnected == true;
    public string HardDiskName => _session.HardDisk is { IsConnected: true, ImageName: { } name }
        ? name
        : Loc.GetString("AppleLisa_NoHardDisk");
    public string? HardDiskError => _session.HardDiskError == MediaInUseException.MessageKey && _attemptedHardDiskPath is { } path
        ? MediaInUseException.Describe(_session.HardDiskError, path, Loc)
        : _session.HardDiskError;

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        _ = modifiers;
        if (!AppleLisaKeyboardMap.TryGetKeyCode(key, out byte keyCode)) return false;
        if (_pressedHostKeys.ContainsKey(key)) return true;

        if (_pressedKeyCodeCounts.TryGetValue(keyCode, out int count))
        {
            _pressedHostKeys.Add(key, keyCode);
            _pressedKeyCodeCounts[keyCode] = count + 1;
        }
        else
        {
            if (!_session.SendKeyEvent(keyCode, true)) return true;
            _pressedHostKeys.Add(key, keyCode);
            _pressedKeyCodeCounts.Add(keyCode, 1);
        }

        return true;
    }

    public void HandleKeyUp(Key key)
    {
        if (!_pressedHostKeys.Remove(key, out byte keyCode)) return;
        if (_pressedKeyCodeCounts[keyCode] == 1)
        {
            _pressedKeyCodeCounts.Remove(keyCode);
            _ = _session.SendKeyEvent(keyCode, false);
        }
        else
        {
            _pressedKeyCodeCounts[keyCode]--;
        }
    }

    public void ReleaseKeys()
    {
        foreach (byte keyCode in _pressedKeyCodeCounts.Keys) _ = _session.SendKeyEvent(keyCode, false);
        _pressedHostKeys.Clear();
        _pressedKeyCodeCounts.Clear();
    }

    public bool InsertHardDisk(string filePath, bool writable)
    {
        _attemptedHardDiskPath = filePath;
        bool result = _session.InsertHardDisk(filePath, writable);
        NotifyHardDisk();
        return result;
    }
    public bool EjectHardDisk()
    {
        _attemptedHardDiskPath = null;
        bool result = _session.EjectHardDisk();
        NotifyHardDisk();
        return result;
    }
    public override EmulatorRuntimeStatus GetStatus() => base.GetStatus() with { MountedDiskPath = _session.MountedDiskPath };
    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        _attemptedDiskPath = filePath;
        bool result = _session.InsertDisk(filePath, driveIndex);
        NotifyDisk();
        return result;
    }
    public override bool EjectDisk(int driveIndex = 0)
    {
        _attemptedDiskPath = null;
        bool result = _session.EjectDisk(driveIndex);
        NotifyDisk();
        return result;
    }

    public bool SaveDisk(int driveIndex = 0)
    {
        bool result = _session.SaveDisk(driveIndex);
        NotifyDisk();
        return result;
    }

    /// <summary>The disk's unsaved writes change while the guest runs, so the panel is refreshed with the machine.</summary>
    protected override void OnMachineTick() => NotifyDisk();

    // The disk panel binds every one of these, so each is raised, not only the one an operation changed.
    private void NotifyDisk()
    {
        OnPropertyChanged(nameof(IsDiskInserted)); OnPropertyChanged(nameof(IsDiskUnsaved)); OnPropertyChanged(nameof(DiskName));
        OnPropertyChanged(nameof(DiskDrives)); OnPropertyChanged(nameof(MediaError));
    }

    private void NotifyHardDisk()
    {
        OnPropertyChanged(nameof(HardDisk)); OnPropertyChanged(nameof(IsHardDiskInserted));
        OnPropertyChanged(nameof(HardDiskName)); OnPropertyChanged(nameof(HardDiskError));
    }

    [RelayCommand]
    private void SaveDiskToFile() => SaveDisk(0);

    [RelayCommand]
    private void InsertDisk() => BrowseAndInsert();

    [RelayCommand]
    private void EjectDisk() => EjectDisk(0);

    [RelayCommand]
    private void AttachHardDisk() => BrowseAndInsertHardDisk();

    [RelayCommand]
    private void DetachHardDisk() => EjectHardDisk();

    private void BrowseAndInsert()
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("AppleLisa_DiskBrowseTitle"),
            Filter = Loc.GetString("AppleLisa_DiskFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) InsertDisk(dialog.FileName, 0);
    }

    private void BrowseAndInsertHardDisk()
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("AppleLisa_HardDiskBrowseTitle"),
            Filter = Loc.GetString("AppleLisa_HardDiskFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) InsertHardDisk(dialog.FileName, writable: true);
    }

    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);
    protected override void OnDisposing() { ReleaseKeys(); Serial.Dispose(); _audioPlayer.Dispose(); base.OnDisposing(); }
}
