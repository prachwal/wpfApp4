using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Modules.Macintosh.Services;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Macintosh;

public sealed partial class MacintoshViewModel : ProfileConfiguredRasterMachineViewModel, IConsoleKeyHandler, IEmulatorSerialHost, IEmulatorDiskDrives, IEmulatorPortsController
{
    private readonly MacintoshEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private string? _attemptedDiskPath;
    private readonly Dictionary<Key, byte> _pressedHostKeys = [];
    private readonly Dictionary<byte, int> _pressedKeyCodeCounts = [];
    private readonly WinMmPcmPlayer _audioPlayer;
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("serial", "Serial (Modem / Printer)", MachinePortKind.Serial, MachinePortGroup.SerialParallel, "DB-9 / Mini-DIN 8 SCC (Zilog 8530)"),
        new("scsi", "SCSI", MachinePortKind.HardDisk, MachinePortGroup.ExpansionStorage, "DB-25 SCSI Bus (Mac Plus)"),
        new("floppy", "Floppy", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "DB-19 External Sony 400K/800K Floppy"),
        new("keyboard-mouse", "Keyboard / Mouse", MachinePortKind.Keyboard, MachinePortGroup.GameControllers, "RJ-11 Keyboard + DB-9 Quadrature Mouse / ADB"),
        new("audio-video", "Audio / Video", MachinePortKind.Video, MachinePortGroup.CoreAv, "Built-in 9\" CRT + 3.5mm Mono Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("internal-floppy", "Internal Floppy Drive", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "Internal Sony 3.5\" Drive")
    ];

    public MacintoshViewModel(MacintoshEmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null, IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, "macintosh", "Nav_Macintosh", "000000", fullscreenService)
    {
        _session = session; _localization = localization;
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => true);
        _audioPlayer = new WinMmPcmPlayer(session.ReadSamples, session.SampleRate, "Macintosh-Audio");
        settings.SettingsChanged += (_, current) => _audioPlayer.UpdateSettings(current.AudioDeviceId, current.AudioVolumePercent, current.AudioMuted);
        _audioPlayer.UpdateSettings(settings.Current.AudioDeviceId, settings.Current.AudioVolumePercent, settings.Current.AudioMuted);
    }

    public override string StateFileExtension => ".macstate";
    public override string InputLabel => Loc.GetString("Macintosh_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    public string FirmwareStatus => _session.HasRom ? Loc.GetString("Macintosh_RomReady") : Loc.GetString("Macintosh_RomMissing");
    public bool IsDiskInserted => _session.MountedDiskPath is not null;
    public bool IsDiskUnsaved => _session.DiskDrives[0].UnsavedChanges;
    public string DiskName => NameOfDrive(0);
    public bool IsDisk2Inserted => _session.DiskPathOf(1) is not null;
    public bool IsDisk2Unsaved => _session.DiskDrives[1].UnsavedChanges;
    public string Disk2Name => NameOfDrive(1);
    private string NameOfDrive(int index) => _session.DiskPathOf(index) is { } path
        ? Path.GetFileName(path) + (_session.DiskDrives[index].UnsavedChanges ? Loc.GetString("Macintosh_Unsaved") : string.Empty)
        : Loc.GetString("Macintosh_NoDisk");
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => _session.DiskDrives;
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _attemptedDiskPath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        _ = modifiers;
        if (!MacintoshKeyboardMap.TryGetKeyCode(key, out byte keyCode)) return false;
        if (_pressedHostKeys.ContainsKey(key)) return true;

        _pressedHostKeys.Add(key, keyCode);
        if (_pressedKeyCodeCounts.TryGetValue(keyCode, out int count))
        {
            _pressedKeyCodeCounts[keyCode] = count + 1;
        }
        else
        {
            _pressedKeyCodeCounts.Add(keyCode, 1);
            _session.SendKey(keyCode, true);
        }

        return true;
    }

    public void HandleKeyUp(Key key)
    {
        if (!_pressedHostKeys.Remove(key, out byte keyCode)) return;
        if (_pressedKeyCodeCounts[keyCode] == 1)
        {
            _pressedKeyCodeCounts.Remove(keyCode);
            _session.SendKey(keyCode, false);
        }
        else
        {
            _pressedKeyCodeCounts[keyCode]--;
        }
    }

    public void ReleaseKeys()
    {
        foreach (byte keyCode in _pressedKeyCodeCounts.Keys) _session.SendKey(keyCode, false);
        _pressedHostKeys.Clear();
        _pressedKeyCodeCounts.Clear();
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

    protected override void OnMachineTick() => NotifyDisk();

    private void NotifyDisk()
    {
        OnPropertyChanged(nameof(IsDiskInserted)); OnPropertyChanged(nameof(IsDiskUnsaved)); OnPropertyChanged(nameof(DiskName));
        OnPropertyChanged(nameof(IsDisk2Inserted)); OnPropertyChanged(nameof(IsDisk2Unsaved)); OnPropertyChanged(nameof(Disk2Name)); OnPropertyChanged(nameof(MediaError));
    }

    [RelayCommand]
    private void SaveDiskToFile() => SaveDisk(0);

    [RelayCommand]
    private void SaveDisk2ToFile() => SaveDisk(1);

    [RelayCommand]
    private void InsertDisk() => BrowseAndInsert(0);

    [RelayCommand]
    private void InsertDisk2() => BrowseAndInsert(1);

    private void BrowseAndInsert(int driveIndex)
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("Macintosh_DiskBrowseTitle"),
            Filter = _localization.GetString("Macintosh_DiskFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) InsertDisk(dialog.FileName, driveIndex);
    }

    [RelayCommand]
    private void EjectDisk() => EjectDisk(0);

    [RelayCommand]
    private void EjectDisk2() => EjectDisk(1);

    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);
    protected override void OnDisposing() { ReleaseKeys(); Serial.Dispose(); _audioPlayer.Dispose(); base.OnDisposing(); }
}
