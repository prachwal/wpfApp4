using System.IO;
using System.Windows.Input;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.BbcMicro.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.BbcMicro.ViewModels;

public sealed partial class BbcMicroViewModel : RasterMachineViewModel,
    IEmulatorJoystickController, IEmulatorCartridgeController, IEmulatorProfileSelector, IConsoleKeyHandler
{
    private readonly BbcMicroEmulatorSession _session;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;

    public BbcMicroViewModel(
        BbcMicroEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, BbcMicroModule.ModuleId, "Nav_BbcMicro", "8000", fullscreenService)
    {
        _session = session;
        _settings = settings;

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "BbcMicro-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".bbcstate";
    public override string InputLabel => Loc.GetString("BbcMicro_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug6502");

    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("BbcMicro_NoCartridge");
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];

    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port is not (1 or 2))
        {
            return false;
        }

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
        return result;
    }

    public bool EjectCartridge()
    {
        bool result = _session.EjectCartridge();
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        return result;
    }

    public override bool InsertDisk(string filePath, int driveIndex = 0) => _session.InsertDisk(filePath, driveIndex);

    public override bool EjectDisk(int driveIndex = 0) => _session.EjectDisk(driveIndex);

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

    protected override void OnDisposing()
    {
        _ = _session.StopWavRecording();
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
