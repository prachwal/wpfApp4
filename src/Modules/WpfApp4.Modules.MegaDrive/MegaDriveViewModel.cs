using System.IO;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.MegaDrive.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.MegaDrive;

public sealed partial class MegaDriveViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorJoystickController, IEmulatorCartridgeController, IEmulatorPortsController
{
    private readonly MegaDriveEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;

    public MegaDriveViewModel(MegaDriveEmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, "megadrive", "Nav_MegaDrive", "000200", fullscreenService)
    {
        _session = session; _settings = settings; _localization = localization;
        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "MegaDrive-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".mdstate";
    public override string InputLabel => Loc.GetString("MegaDrive_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("MegaDrive_NoCartridge");
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _session.CartridgePath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization) : _session.LastError;
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("joy1", "Controller 1", MachinePortKind.Gamepad, MachinePortGroup.GameControllers, "DE-9 Control Port 1", IsHotPlugSupported: true),
        new("joy2", "Controller 2", MachinePortKind.Gamepad, MachinePortGroup.GameControllers, "DE-9 Control Port 2", IsHotPlugSupported: true),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "8-pin DIN (RGB / Composite / Mono Audio) + 3.5mm Stereo")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("cartridge", "Cartridge Slot", MachinePortKind.Cartridge, MachinePortGroup.ExpansionStorage, "64-pin Mega Drive / Genesis Cartridge Slot"),
        new("expansion", "Expansion Port", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "Side Edge Expansion Bus (Mega-CD)")
    ];
    protected override IWavRecordingSession? WavSession => _session;
    protected override bool CanStepFrame => _session.IsCartridgeInserted;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port is < 1 or > 2) return false;
        ushort buttons = (ushort)((up ? 1 : 0) | (down ? 2 : 0) | (left ? 4 : 0) | (right ? 8 : 0) | (fire ? 16 : 0));
        if (port == 1) _session.SetJoystick(1, buttons); else _session.SetJoystick(2, buttons);
        return true;
    }

    public bool InsertCartridge(string filePath)
    {
        bool result = _session.InsertCartridge(filePath);
        OnPropertyChanged(nameof(IsCartridgeInserted)); OnPropertyChanged(nameof(CartridgeName)); OnPropertyChanged(nameof(MediaError));
        return result;
    }

    public bool EjectCartridge()
    {
        bool result = _session.EjectCartridge();
        OnPropertyChanged(nameof(IsCartridgeInserted)); OnPropertyChanged(nameof(CartridgeName)); OnPropertyChanged(nameof(MediaError));
        return result;
    }

    [RelayCommand]
    private void BrowseCartridge()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("MegaDrive_CartridgeBrowseTitle"),
            Filter = _localization.GetString("MegaDrive_CartridgeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) InsertCartridge(dialog.FileName);
    }

    [RelayCommand]
    private void EjectCartridgeCommand() => EjectCartridge();

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);
    private void UpdateAudioSettings(UserSettings settings) => _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);
    protected override void OnDisposing()
    {
        _session.StopWavRecording(); _audioPlayer.Dispose(); _settings.SettingsChanged -= OnSettingsChanged; base.OnDisposing();
    }
}
