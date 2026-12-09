using WpfApp4.Modules.Macintosh.Services;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Macintosh;

public sealed partial class MacintoshViewModel : RasterMachineViewModel
{
    private readonly MacintoshEmulatorSession _session;
    private readonly WinMmPcmPlayer _audioPlayer;

    public MacintoshViewModel(MacintoshEmulatorSession session, IUserSettingsService settings, ILocalizationService localization)
        : base(session, settings, localization, "macintosh", "Nav_Macintosh", "000000")
    {
        _session = session;
        _audioPlayer = new WinMmPcmPlayer(session.ReadSamples, session.SampleRate, "Macintosh-Audio");
        settings.SettingsChanged += (_, current) => _audioPlayer.UpdateSettings(current.AudioDeviceId, current.AudioVolumePercent, current.AudioMuted);
        _audioPlayer.UpdateSettings(settings.Current.AudioDeviceId, settings.Current.AudioVolumePercent, settings.Current.AudioMuted);
    }

    public override string StateFileExtension => ".macstate";
    public override string InputLabel => Loc.GetString("Macintosh_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    public string FirmwareStatus => _session.HasRom ? Loc.GetString("Macintosh_RomReady") : Loc.GetString("Macintosh_RomMissing");
    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);
}
