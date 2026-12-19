using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.CreatiVision.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.CreatiVision.ViewModels;

public sealed partial class CreatiVisionViewModel : RasterMachineViewModel,
    IEmulatorJoystickController, IEmulatorCartridgeController, IConsoleKeyHandler
{
    private readonly CreatiVisionEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;

    public CreatiVisionViewModel(
        CreatiVisionEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, CreatiVisionModule.ModuleId, "Nav_CreatiVision", "8000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "CreatiVision-Audio");
    }

    public override string StateFileExtension => ".cvstate";
    public override string InputLabel => Loc.GetString("CreatiVision_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug6502");

    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("CreatiVision_NoCartridge");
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
        _session.SetJoystick(port, buttons);
        return true;
    }

    public bool InsertCartridge(string filePath) => _session.InsertCartridge(filePath);

    public bool EjectCartridge() => _session.EjectCartridge();

    public bool HandleKeyDown(Key key, ModifierKeys modifiers) => false;
    public void HandleKeyUp(Key key) { }
    public void ReleaseKeys() { }
}
