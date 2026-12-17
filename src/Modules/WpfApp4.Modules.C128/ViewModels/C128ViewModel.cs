using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.C128.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.C128.ViewModels;

public sealed partial class C128ViewModel : RasterMachineViewModel, IEmulatorVideoConnection, IEmulatorJoystickController
{
    private readonly C128EmulatorSession _session;
    private readonly WinMmPcmPlayer _audio;
    private readonly IUserSettingsService _settings;

    public C128ViewModel(C128EmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null, IGamepadInputService? gamepad = null)
        : base(session, settings, localization, C128Module.ModuleId, "Nav_C128", "0000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _audio = new(session.ReadAudioSamples, C128EmulatorSession.AudioSampleRate, "C128-Audio");
        ApplyAudioSettings(settings.Current);
        settings.SettingsChanged += OnSettingsChanged;
        VideoChoices = [new("40-column", localization.GetString("C128_Video40")), new("80-column", localization.GetString("C128_Video80"))];
        if (gamepad is not null) session.HostJoystick = () => ReadGamepad(gamepad.GetState(0));
        Refresh();
    }

    public override string StateFileExtension => ".c128state";
    public override string InputLabel => Loc.GetString("C128_Input");
    protected override bool CanStepFrame => _session.HasValidRoms;
    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audio.Start();
    protected override void StopAudio() => _audio.Stop();
    protected override void SetAudioPaused(bool paused) => _audio.SetPaused(paused);
    protected override void OnDisposing()
    {
        _settings.SettingsChanged -= OnSettingsChanged;
        _audio.Dispose();
    }

    private void OnSettingsChanged(object? sender, UserSettings settings) => ApplyAudioSettings(settings);

    private void ApplyAudioSettings(UserSettings settings) => _audio.UpdateSettings(settings.AudioDeviceId,
        settings.AudioVolumePercent, settings.AudioMuted, settings.AudioOutputChannelMode,
        settings.AudioOutputSampleRate, settings.AudioOutputBufferMs);
    protected override string DescribeUnavailableProfile(string profileId) => Loc.GetString("C128_RomMissing");
    public string RomStatus => Loc.GetString(_session.HasValidRoms ? "C128_RomReady" : "C128_RomMissing");
    public IReadOnlyList<string> VideoConnectionOptions { get; } = ["40-column", "80-column"];
    public sealed record VideoChoice(string Id, string Label);
    public IReadOnlyList<VideoChoice> VideoChoices { get; }
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];
    public int GamepadPort
    {
        get => _session.HostJoystickPort;
        set
        {
            if (value is not (1 or 2)) return;
            _session.HostJoystickPort = value;
            OnPropertyChanged();
        }
    }

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire) =>
        _session.SetJoystick(port, ToButtons(up, down, left, right, fire));

    private static JoystickButtons ToButtons(bool up, bool down, bool left, bool right, bool fire) =>
        (up ? JoystickButtons.Up : 0) | (down ? JoystickButtons.Down : 0) | (left ? JoystickButtons.Left : 0)
        | (right ? JoystickButtons.Right : 0) | (fire ? JoystickButtons.Fire : 0);

    private static JoystickButtons ReadGamepad(GamepadState pad) => !pad.IsConnected ? JoystickButtons.None
        : ToButtons(pad.Buttons.HasFlag(GamepadButtons.DPadUp) || pad.LeftThumbY > 0.5,
            pad.Buttons.HasFlag(GamepadButtons.DPadDown) || pad.LeftThumbY < -0.5,
            pad.Buttons.HasFlag(GamepadButtons.DPadLeft) || pad.LeftThumbX < -0.5,
            pad.Buttons.HasFlag(GamepadButtons.DPadRight) || pad.LeftThumbX > 0.5, pad.Buttons.HasFlag(GamepadButtons.A));
    public string VideoConnection => _session.Display80 ? VideoConnectionOptions[1] : VideoConnectionOptions[0];

    public string SelectedVideoConnection
    {
        get => VideoConnection;
        set => _ = SetVideoConnection(value);
    }

    public bool SetVideoConnection(string value)
    {
        int index = VideoConnectionOptions.ToList().FindIndex(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        _session.SetDisplay80(index == 1);
        OnPropertyChanged(nameof(SelectedVideoConnection));
        OnPropertyChanged(nameof(VideoConnection));
        InvalidateFrame();
        Present();
        return true;
    }

    [ObservableProperty]
    public partial bool HasDisk { get; set; }

    [ObservableProperty]
    public partial string DiskName { get; set; } = string.Empty;

    private string? _cpuName;

    protected override void OnMachineTick() => Refresh();

    private void Refresh()
    {
        var media = _session.MediaInUse;
        HasDisk = media.Count != 0;
        DiskName = HasDisk ? Path.GetFileName(media[0].Path) : Loc.GetString("C128_NoDisk");
        string cpu = _session.CpuArchitecture;
        if (_cpuName != cpu)
        {
            _cpuName = cpu;
            OnPropertyChanged(nameof(CpuArchitecture));
        }
        OnPropertyChanged(nameof(RomStatus));
        OnPropertyChanged(nameof(SelectedVideoConnection));
    }

    [RelayCommand]
    private void BrowseDisk()
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("C128_Insert"),
            Filter = "Commodore disks (*.d64;*.prg)|*.d64;*.prg|All files (*.*)|*.*",
            InitialDirectory = SampleDirectoryLocator.Resolve("c64") ?? string.Empty
        };
        if (FileDialogs.Show(dialog)) _ = InsertDisk(dialog.FileName);
    }

    [RelayCommand]
    private void EjectMountedDisk() => _ = EjectDisk();

    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        bool ok = driveIndex == 0 && _session.InsertDisk(filePath);
        Refresh();
        return ok;
    }

    public override bool EjectDisk(int driveIndex = 0)
    {
        bool ok = driveIndex == 0 && _session.EjectDisk();
        Refresh();
        return ok;
    }
}
