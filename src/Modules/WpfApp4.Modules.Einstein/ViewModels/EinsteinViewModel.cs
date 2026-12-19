using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Einstein.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Einstein.ViewModels;

public sealed partial class EinsteinViewModel : RasterMachineViewModel,
    IEmulatorJoystickController, IEmulatorCartridgeController, IEmulatorProfileSelector
{
    private readonly EinsteinEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;

    public EinsteinViewModel(
        EinsteinEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, EinsteinModule.ModuleId, "Nav_Einstein", "8000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "Einstein-Audio");
    }

    public override string StateFileExtension => ".einstate";
    public override string InputLabel => Loc.GetString("Einstein_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_DebugZ80");

    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("Einstein_NoDisk");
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
        _session.SetJoystickButton(port, buttons, false);
        return true;
    }

    public bool InsertCartridge(string filePath) => _session.InsertCartridge(filePath);

    public bool EjectCartridge() => _session.EjectCartridge();
}
