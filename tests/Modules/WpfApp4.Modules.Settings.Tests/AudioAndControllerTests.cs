using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Modules.Settings.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using WpfApp4.ViewModels.Controllers;
using Xunit;

namespace WpfApp4.Modules.Settings.Tests;

public sealed class AudioAndControllerTests
{
    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");

        public string this[string key] => key;

        public event PropertyChangedEventHandler? PropertyChanged;

        public event EventHandler<CultureInfo>? LanguageChanged;

        public string GetString(string key) => key;

        public string Format(string key, params object[] args) =>
            $"{key}:{string.Join(",", args)}";

        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();

        public void SetLanguage(string cultureName)
        {
            CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentCulture)));
            LanguageChanged?.Invoke(this, CurrentCulture);
        }
    }

    private sealed class StubThemeService : IThemeService
    {
        public AppTheme CurrentTheme { get; private set; } = AppTheme.System;

        public event EventHandler<AppTheme>? ThemeChanged;

        public void ApplyTheme(AppTheme theme)
        {
            CurrentTheme = theme;
            ThemeChanged?.Invoke(this, theme);
        }
    }

    private sealed class StubVersionProvider : IAppVersionProvider
    {
        public string InformationalVersion => "1.0.0";
        public string FileVersion => "1.0.0.0";
    }

    private sealed class StubShellService : IShellService
    {
        public bool OpenFolder(string folderPath) => true;
        public bool SelectFileInExplorer(string filePath) => true;
        public bool OpenUrl(string url) => true;
    }

    private sealed class StubNavigationService : INavigationService
    {
        public ViewModelBase? CurrentViewModel => null;
        public bool CanGoBack => false;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<ViewModelBase>? CurrentViewModelChanged { add { } remove { } }
        public Task<bool> NavigateToAsync<TViewModel>(object? parameter = null) where TViewModel : ViewModelBase => Task.FromResult(true);
        public Task<bool> NavigateToAsync(Type viewModelType, object? parameter = null) => Task.FromResult(true);
        public Task<bool> GoBackAsync() => Task.FromResult(false);
    }

    private sealed class StubModuleCatalog : IModuleCatalog
    {
        public IReadOnlyList<IAppModule> LoadedModules => [];
        public IReadOnlyList<LoadedModuleInfo> Entries => [];
        public bool IsModuleLoaded(string moduleId) => false;
        public IAppModule? GetModule(string moduleId) => null;
    }

    private sealed class InMemoryUserSettingsService(UserSettings? initial = null) : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = initial ?? UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => @"C:\Temp\settings.json";
        public event EventHandler<UserSettings>? SettingsChanged;

        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }

        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            Current = UserSettings.CreateDefault(AppTheme.System);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }
    }

    private sealed class FakeAudioDeviceService : IAudioDeviceService
    {
        public List<AudioOutputDeviceInfo> Devices { get; } =
        [
            new(IAudioDeviceService.DefaultDeviceId, -1, "System Default", 2, true),
            new("0", 0, "Speakers (Realtek)", 2, false),
            new("1", 1, "Headphones (USB DAC)", 2, false)
        ];

        public List<AudioInputDeviceInfo> InputDevices { get; } =
        [
            new(IAudioDeviceService.DefaultDeviceId, -1, "System Default (Wave Mapper)", 1, true),
            new("winmm-in:0", 0, "Microphone (USB)", 1, false)
        ];

        public List<(string? DeviceId, int VolumePercent)> PlayedTones { get; } = [];

        public List<(string? DeviceId, int VolumePercent, AudioOutputChannelMode ChannelMode, int SampleRate)> PlayedToneDetails { get; } = [];

        public IReadOnlyList<AudioOutputDeviceInfo> GetOutputDevices() => Devices;

        public IReadOnlyList<AudioInputDeviceInfo> GetInputDevices() => InputDevices;

        public Task PlayTestToneAsync(string? deviceId, int volumePercent, CancellationToken cancellationToken = default) =>
            PlayTestToneAsync(deviceId, volumePercent, AudioOutputChannelMode.Both, 44_100, cancellationToken);

        public Task PlayTestToneAsync(
            string? deviceId,
            int volumePercent,
            AudioOutputChannelMode channelMode,
            int sampleRate = 44_100,
            CancellationToken cancellationToken = default)
        {
            PlayedTones.Add((deviceId, volumePercent));
            PlayedToneDetails.Add((deviceId, volumePercent, channelMode, sampleRate));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeGamepadInputService : IGamepadInputService
    {
        public GamepadState NextState { get; set; } = new(false, 0, GamepadButtons.None, 0, 0, 0, 0, 0, 0);

        public List<(int Slot, double Left, double Right)> VibrationCalls { get; } = [];

        public GamepadState GetState(int slotIndex, double deadzone = 0.12) => NextState with { SlotIndex = slotIndex };

        public IReadOnlyList<int> GetConnectedSlots() => NextState.IsConnected ? [NextState.SlotIndex] : [];

        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor)
        {
            VibrationCalls.Add((slotIndex, leftMotor, rightMotor));
            return true;
        }
    }

    private static SettingsViewModel CreateViewModel(
        InMemoryUserSettingsService settingsService,
        FakeAudioDeviceService audioService,
        FakeGamepadInputService gamepadService) =>
        new(
            new StubThemeService(),
            settingsService,
            new StubVersionProvider(),
            new StubLocalizationService(),
            new StubShellService(),
            new StubNavigationService(),
            new StubModuleCatalog(),
            Options.Create(new AppOptions()),
            NullLogger<SettingsViewModel>.Instance,
            audioService,
            gamepadService);

    [Fact]
    public async Task SettingsViewModel_AudioSettings_TracksDraftPlaysTestToneAndPersists()
    {
        InMemoryUserSettingsService settingsService = new();
        FakeAudioDeviceService audioService = new();
        FakeGamepadInputService gamepadService = new();
        using SettingsViewModel vm = CreateViewModel(settingsService, audioService, gamepadService);

        Assert.Equal(3, vm.AvailableAudioDevices.Count);
        Assert.Equal(IAudioDeviceService.DefaultDeviceId, vm.SelectedAudioDeviceId);
        Assert.Equal(2, vm.AvailableAudioInputDevices.Count);
        Assert.Equal(IAudioDeviceService.DefaultDeviceId, vm.SelectedAudioInputDeviceId);
        Assert.Equal(80, vm.AudioVolumePercent);
        Assert.False(vm.AudioMuted);
        Assert.Equal(AudioOutputChannelMode.Both, vm.SelectedAudioOutputChannelMode);
        Assert.Equal(AudioInputSource.HostInput, vm.SelectedAudioInputSource);
        Assert.Equal(AudioInputChannelMode.MonoMix, vm.SelectedAudioInputChannelMode);
        Assert.Equal(100, vm.AudioInputVolumePercent);
        Assert.Equal(44_100, vm.SelectedAudioOutputSampleRate);
        Assert.Equal(20, vm.SelectedAudioOutputBufferMs);
        Assert.Equal(44_100, vm.SelectedAudioInputSampleRate);
        Assert.Equal(16, vm.SelectedAudioInputBitsPerSample);
        Assert.False(vm.HasUnsavedChanges);

        vm.SelectedAudioDeviceId = "1";
        vm.SelectedAudioInputDeviceId = "winmm-in:0";
        vm.AudioVolumePercent = 65;
        vm.SelectedAudioOutputChannelMode = AudioOutputChannelMode.Left;
        vm.SelectedAudioInputSource = AudioInputSource.Combined;
        vm.SelectedAudioInputChannelMode = AudioInputChannelMode.RightOnly;
        vm.AudioInputVolumePercent = 150;
        vm.SelectedAudioOutputSampleRate = 48_000;
        vm.SelectedAudioOutputBufferMs = 40;
        vm.SelectedAudioInputSampleRate = 22_050;
        vm.SelectedAudioInputBitsPerSample = 8;
        Assert.True(vm.HasUnsavedChanges);

        await vm.PlayAudioTestToneCommand.ExecuteAsync(null);
        Assert.Single(audioService.PlayedTones);
        Assert.Equal(("1", 65), audioService.PlayedTones[0]);
        Assert.Equal(("1", 65, AudioOutputChannelMode.Left, 48_000), audioService.PlayedToneDetails[0]);

        vm.AudioMuted = true;
        await vm.PlayAudioTestToneCommand.ExecuteAsync(null);
        Assert.Equal(2, audioService.PlayedTones.Count);
        Assert.Equal(("1", 0), audioService.PlayedTones[1]);
        Assert.Equal(("1", 0, AudioOutputChannelMode.Left, 48_000), audioService.PlayedToneDetails[1]);

        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal("1", settingsService.Current.AudioDeviceId);
        Assert.Equal("winmm-in:0", settingsService.Current.AudioInputDeviceId);
        Assert.Equal(65, settingsService.Current.AudioVolumePercent);
        Assert.True(settingsService.Current.AudioMuted);
        Assert.Equal(AudioOutputChannelMode.Left, settingsService.Current.AudioOutputChannelMode);
        Assert.Equal(AudioInputSource.Combined, settingsService.Current.AudioInputSource);
        Assert.Equal(AudioInputChannelMode.RightOnly, settingsService.Current.AudioInputChannelMode);
        Assert.Equal(150, settingsService.Current.AudioInputVolumePercent);
        Assert.Equal(48_000, settingsService.Current.AudioOutputSampleRate);
        Assert.Equal(40, settingsService.Current.AudioOutputBufferMs);
        Assert.Equal(22_050, settingsService.Current.AudioInputSampleRate);
        Assert.Equal(8, settingsService.Current.AudioInputBitsPerSample);
        Assert.False(vm.HasUnsavedChanges);

        await vm.ResetDefaultsCommand.ExecuteAsync(null);
        Assert.Equal(IAudioDeviceService.DefaultDeviceId, vm.SelectedAudioDeviceId);
        Assert.Equal(IAudioDeviceService.DefaultDeviceId, vm.SelectedAudioInputDeviceId);
        Assert.Equal(80, vm.AudioVolumePercent);
        Assert.False(vm.AudioMuted);
        Assert.Equal(AudioOutputChannelMode.Both, vm.SelectedAudioOutputChannelMode);
        Assert.Equal(AudioInputSource.HostInput, vm.SelectedAudioInputSource);
        Assert.Equal(AudioInputChannelMode.MonoMix, vm.SelectedAudioInputChannelMode);
        Assert.Equal(100, vm.AudioInputVolumePercent);
        Assert.Equal(44_100, vm.SelectedAudioOutputSampleRate);
        Assert.Equal(20, vm.SelectedAudioOutputBufferMs);
        Assert.Equal(44_100, vm.SelectedAudioInputSampleRate);
        Assert.Equal(16, vm.SelectedAudioInputBitsPerSample);
    }

    [Fact]
    public void WinMmPcmPlayer_ExpandMonoToStereo_MapsChannelsAsConfigured()
    {
        short[] mono = [1000, -2000];
        short[] stereo = new short[4];

        WinMmPcmPlayer.ExpandMonoToStereo(mono, stereo, AudioOutputChannelMode.Left);
        Assert.Equal(new short[] { 1000, 0, -2000, 0 }, stereo);

        WinMmPcmPlayer.ExpandMonoToStereo(mono, stereo, AudioOutputChannelMode.Right);
        Assert.Equal(new short[] { 0, 1000, 0, -2000 }, stereo);

        WinMmPcmPlayer.ExpandMonoToStereo(mono, stereo, AudioOutputChannelMode.Both);
        Assert.Equal(new short[] { 1000, 1000, -2000, -2000 }, stereo);
    }

    [Fact]
    public void WinMmPcmRecorder_ProcessInputSamples_DownmixesAndAppliesClampedGain()
    {
        short[] stereo = [10_000, -2_000, 20_000, -20_000];
        short[] mono = new short[2];

        WinMmPcmRecorder.ProcessInputSamples(stereo, mono, 2, AudioInputChannelMode.MonoMix, 100);
        Assert.Equal(new short[] { 4_000, 0 }, mono);

        WinMmPcmRecorder.ProcessInputSamples(stereo, mono, 2, AudioInputChannelMode.LeftOnly, 200);
        Assert.Equal(new short[] { 20_000, short.MaxValue }, mono);

        WinMmPcmRecorder.ProcessInputSamples(stereo, mono, 2, AudioInputChannelMode.RightOnly, 50);
        Assert.Equal(new short[] { -1_000, -10_000 }, mono);

        WinMmPcmRecorder.ProcessInputSamples(new short[] { 12_000, -12_000 }, mono, 1, AudioInputChannelMode.RightOnly, 300);
        Assert.Equal(new short[] { 24_000, -24_000 }, mono);

        WinMmPcmRecorder.ProcessInputSamples(stereo, mono, 2, AudioInputChannelMode.MonoMix, 0);
        Assert.Equal(new short[] { 0, 0 }, mono);
    }

    [Fact]
    public void WinMmPcmRecorder_ProcessInputBytes_Converts8BitUnsignedWithChannelsAndGain()
    {
        byte[] monoBytes = [0, 128, 255];
        short[] monoOut = new short[3];

        int monoCount = WinMmPcmRecorder.ProcessInputBytes(monoBytes, 1, AudioInputChannelMode.MonoMix, 100, monoOut);
        Assert.Equal(3, monoCount);
        Assert.Equal(new short[] { short.MinValue, 0, 32_512 }, monoOut);

        byte[] stereoBytes = [168, 88, 228, 28]; // (+40, -40) << 8 = (+10240, -10240), (+100, -100) << 8 = (+25600, -25600)
        short[] stereoOut = new short[2];

        int mixCount = WinMmPcmRecorder.ProcessInputBytes(stereoBytes, 2, AudioInputChannelMode.MonoMix, 100, stereoOut);
        Assert.Equal(2, mixCount);
        Assert.Equal(new short[] { 0, 0 }, stereoOut);

        _ = WinMmPcmRecorder.ProcessInputBytes(stereoBytes, 2, AudioInputChannelMode.LeftOnly, 200, stereoOut);
        Assert.Equal(new short[] { 20_480, short.MaxValue }, stereoOut);

        _ = WinMmPcmRecorder.ProcessInputBytes(stereoBytes, 2, AudioInputChannelMode.RightOnly, 50, stereoOut);
        Assert.Equal(new short[] { -5_120, -12_800 }, stereoOut);

        _ = WinMmPcmRecorder.ProcessInputBytes(stereoBytes, 2, AudioInputChannelMode.MonoMix, 0, stereoOut);
        Assert.Equal(new short[] { 0, 0 }, stereoOut);
    }

    [Fact]
    public void UserSettings_AudioChannelProperties_ParticipateInEqualityAndHashCode()
    {
        UserSettings baseline = UserSettings.Default;
        UserSettings changedOutput = baseline with { AudioOutputChannelMode = AudioOutputChannelMode.Right };
        UserSettings changedInputMode = baseline with { AudioInputChannelMode = AudioInputChannelMode.LeftOnly };
        UserSettings changedSource = baseline with { AudioInputSource = AudioInputSource.OutputLoopback };
        UserSettings changedGain = baseline with { AudioInputVolumePercent = 140 };
        UserSettings changedOutRate = baseline with { AudioOutputSampleRate = 48_000 };
        UserSettings changedOutBuf = baseline with { AudioOutputBufferMs = 40 };
        UserSettings changedInRate = baseline with { AudioInputSampleRate = 22_050 };
        UserSettings changedInBits = baseline with { AudioInputBitsPerSample = 8 };

        Assert.NotEqual(baseline, changedOutput);
        Assert.NotEqual(baseline, changedInputMode);
        Assert.NotEqual(baseline, changedSource);
        Assert.NotEqual(baseline, changedGain);
        Assert.NotEqual(baseline, changedOutRate);
        Assert.NotEqual(baseline, changedOutBuf);
        Assert.NotEqual(baseline, changedInRate);
        Assert.NotEqual(baseline, changedInBits);
        Assert.NotEqual(baseline.GetHashCode(), changedGain.GetHashCode());
        Assert.NotEqual(baseline.GetHashCode(), changedOutRate.GetHashCode());
        Assert.NotEqual(baseline.GetHashCode(), changedOutBuf.GetHashCode());
        Assert.NotEqual(baseline.GetHashCode(), changedInRate.GetHashCode());
        Assert.NotEqual(baseline.GetHashCode(), changedInBits.GetHashCode());
    }

    [Fact]
    public async Task SettingsViewModel_SourceControllerAndTargetDeviceDropdowns_PersistPerTargetMappings()
    {
        InMemoryUserSettingsService settingsService = new();
        FakeAudioDeviceService audioService = new();
        FakeGamepadInputService gamepadService = new();
        using SettingsViewModel vm = CreateViewModel(settingsService, audioService, gamepadService);

        Assert.IsType<XboxControllerViewModel>(vm.SelectedControllerProfile);
        Assert.Equal("xbox", vm.SelectedControllerProfile.ProfileId);
        Assert.Equal(8, vm.AvailableTargetDevices.Count);
        Assert.Equal("joystick-1btn", vm.SelectedTargetDevice?.Id);
        Assert.True(vm.AvailableSourceControllers.Count >= 6);

        // Remap Joystick Fire from A to RB via live capture
        ControllerMappingItem fireMapping = vm.SelectedControllerProfile.Mappings.First(m => m.ActionKey == "Fire");
        Assert.Equal("A", fireMapping.BoundInput);

        vm.SelectedControllerProfile.BeginCaptureCommand.Execute(fireMapping);
        Assert.True(fireMapping.IsCapturing);

        vm.SelectedControllerProfile.UpdateFromState(new GamepadState(
            IsConnected: true,
            SlotIndex: 0,
            Buttons: GamepadButtons.RightShoulder,
            LeftTrigger: 0,
            RightTrigger: 0,
            LeftThumbX: 0,
            LeftThumbY: 0,
            RightThumbX: 0,
            RightThumbY: 0));

        Assert.False(fireMapping.IsCapturing);
        Assert.Equal("RB", fireMapping.BoundInput);
        Assert.True(vm.HasUnsavedChanges);

        // Switch target device to Paddle and capture analog axis RStickX
        vm.SelectedTargetDevice = vm.AvailableTargetDevices.First(t => t.Id == "paddle");
        ControllerMappingItem paddleAxis = vm.SelectedControllerProfile.Mappings.First(m => m.ActionKey == "PaddleAxis");
        Assert.True(paddleAxis.IsAnalogAxis);
        Assert.Equal("LStickX", paddleAxis.BoundInput);

        vm.SelectedControllerProfile.BeginCaptureCommand.Execute(paddleAxis);
        vm.SelectedControllerProfile.UpdateFromState(new GamepadState(
            IsConnected: true,
            SlotIndex: 0,
            Buttons: GamepadButtons.None,
            LeftTrigger: 0,
            RightTrigger: 0,
            LeftThumbX: 0,
            LeftThumbY: 0,
            RightThumbX: 0.85,
            RightThumbY: 0));
        Assert.Equal("RStickX", paddleAxis.BoundInput);

        // Switch source controller to Xbox Slot 2
        vm.SelectedSourceController = vm.AvailableSourceControllers.First(c => c.Id == "xbox-1");
        Assert.Equal(1, vm.SelectedControllerSlotIndex);
        vm.ControllerDeadzonePercent = 20;
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("xbox", settingsService.Current.ControllerProfileId);
        Assert.Equal(1, settingsService.Current.ControllerSlotIndex);
        Assert.Equal(20, settingsService.Current.ControllerDeadzonePercent);
        Assert.Equal("paddle", settingsService.Current.ControllerTargetProfileId);
        Assert.Equal("RB", settingsService.Current.ControllerTargetMappings["joystick-1btn"]["Fire"]);
        Assert.Equal("RStickX", settingsService.Current.ControllerTargetMappings["paddle"]["PaddleAxis"]);

        // Switch source controller to Generic Slot 1 and verify revert restores Xbox + Paddle
        vm.SelectedSourceController = vm.AvailableSourceControllers.First(c => c.Id == "generic-0");
        Assert.IsType<GenericGamepadViewModel>(vm.SelectedControllerProfile);
        Assert.Equal(0, vm.SelectedControllerSlotIndex);
        Assert.True(vm.HasUnsavedChanges);

        vm.RevertCommand.Execute(null);
        Assert.IsType<XboxControllerViewModel>(vm.SelectedControllerProfile);
        Assert.Equal(1, vm.SelectedControllerSlotIndex);
        Assert.Equal("paddle", vm.SelectedTargetDevice?.Id);
        Assert.Equal("RStickX", vm.SelectedControllerProfile.Mappings.First(m => m.ActionKey == "PaddleAxis").BoundInput);
    }

    [Fact]
    public async Task XboxControllerViewModel_UpdateFromState_HighlightsAllControlsAndTestsRumble()
    {
        StubLocalizationService loc = new();
        FakeGamepadInputService gamepad = new();
        XboxControllerViewModel xbox = new(loc, gamepad) { ActiveSlotIndex = 1 };

        GamepadState fullState = new(
            IsConnected: true,
            SlotIndex: 1,
            Buttons: GamepadButtons.A | GamepadButtons.B | GamepadButtons.X | GamepadButtons.Y |
                     GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder |
                     GamepadButtons.Start | GamepadButtons.Back |
                     GamepadButtons.LeftThumb | GamepadButtons.RightThumb |
                     GamepadButtons.DPadUp | GamepadButtons.DPadRight,
            LeftTrigger: 0.75,
            RightTrigger: 1.0,
            LeftThumbX: 1.0,
            LeftThumbY: -1.0,
            RightThumbX: -0.5,
            RightThumbY: 0.5);

        xbox.UpdateFromState(fullState);

        Assert.True(xbox.IsConnected);
        Assert.True(xbox.IsAPressed);
        Assert.True(xbox.IsBPressed);
        Assert.True(xbox.IsXPressed);
        Assert.True(xbox.IsYPressed);
        Assert.True(xbox.IsLbPressed);
        Assert.True(xbox.IsRbPressed);
        Assert.True(xbox.IsStartPressed);
        Assert.True(xbox.IsBackPressed);
        Assert.True(xbox.IsLeftStickPressed);
        Assert.True(xbox.IsRightStickPressed);
        Assert.True(xbox.IsDPadUp);
        Assert.True(xbox.IsDPadRight);
        Assert.False(xbox.IsDPadDown);
        Assert.False(xbox.IsDPadLeft);
        Assert.Equal(75.0, xbox.LeftTriggerPercent);
        Assert.Equal(100.0, xbox.RightTriggerPercent);
        Assert.Equal("1.00, -1.00", xbox.LeftStickText);
        Assert.Equal("-0.50, 0.50", xbox.RightStickText);
        Assert.Equal(48.0, xbox.LeftStickDotX, precision: 2);
        Assert.Equal(48.0, xbox.LeftStickDotY, precision: 2);
        Assert.Equal("A", xbox.LastInputText);
        Assert.True(xbox.Mappings.First(m => m.ActionKey == "Fire").IsActive);

        await xbox.TestRumbleCommand.ExecuteAsync(null);
        Assert.Equal(2, gamepad.VibrationCalls.Count);
        Assert.Equal(1, gamepad.VibrationCalls[0].Slot);
        Assert.True(gamepad.VibrationCalls[0].Left > 0);
        Assert.Equal((1, 0.0, 0.0), gamepad.VibrationCalls[1]);
        Assert.False(xbox.IsRumbling);
    }

    [Theory]
    [InlineData(0, 0.12, 0.0)]
    [InlineData(3000, 0.12, 0.0)]
    [InlineData(-3000, 0.12, 0.0)]
    [InlineData(32767, 0.12, 1.0)]
    [InlineData(-32768, 0.12, -1.0)]
    public void XInputGamepadService_NormalizeAxis_RespectsDeadzoneAndClamps(short raw, double deadzone, double expected)
    {
        double actual = XInputGamepadService.NormalizeAxis(raw, deadzone);
        Assert.Equal(expected, actual, precision: 4);
    }

    [Theory]
    [InlineData(0, -60.0)]
    [InlineData(-100, -60.0)]
    [InlineData(32767, 0.0)]
    [InlineData(16384, -6.0206)]
    public void SettingsViewModel_AmplitudeToDb_ConvertsAndClamps(short peakSample, double expectedDb)
    {
        double actual = SettingsViewModel.AmplitudeToDb(peakSample);
        Assert.Equal(expectedDb, actual, precision: 3);
    }

    [Fact]
    public void SettingsViewModel_AudioInputActiveSummary_TracksDeviceChannelRateAndDepth()
    {
        InMemoryUserSettingsService settingsService = new();
        FakeAudioDeviceService audioService = new();
        FakeGamepadInputService gamepadService = new();
        using SettingsViewModel vm = CreateViewModel(settingsService, audioService, gamepadService);

        Assert.Equal(
            "System Default (Wave Mapper) • Settings_AudioInputChannel_MonoMix • 44100 Hz • 16-bit",
            vm.AudioInputActiveSummary);
        Assert.Equal(SettingsViewModel.MinAudioDb, vm.AudioInputLevelDb);
        Assert.Equal(SettingsViewModel.MinAudioDb, vm.AudioInputPeakDb);
        Assert.Equal("-∞ dB", vm.AudioInputLevelDbText);
        Assert.Equal("Settings_AudioInputPeakFormat:-∞ dB", vm.AudioInputPeakDbText);
        Assert.Empty(vm.AudioInputDbHistory);

        vm.SelectedAudioInputDeviceId = "winmm-in:0";
        vm.SelectedAudioInputChannelMode = AudioInputChannelMode.RightOnly;
        vm.SelectedAudioInputSampleRate = 48_000;
        vm.SelectedAudioInputBitsPerSample = 8;

        Assert.Equal(
            "Microphone (USB) • Settings_AudioInputChannel_RightOnly • 48000 Hz • 8-bit",
            vm.AudioInputActiveSummary);
    }

    [Fact]
    public void SettingsViewModel_OnNavigatedFrom_AutoSavesValidPendingChanges()
    {
        InMemoryUserSettingsService settingsService = new();
        FakeAudioDeviceService audioService = new();
        FakeGamepadInputService gamepadService = new();
        using SettingsViewModel vm = CreateViewModel(settingsService, audioService, gamepadService);

        vm.SelectedAudioInputDeviceId = "winmm-in:0";
        vm.SelectedAudioInputSampleRate = 11_025;
        vm.SelectedAudioInputBitsPerSample = 8;
        Assert.True(vm.HasUnsavedChanges);

        vm.OnNavigatedFrom();

        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("winmm-in:0", settingsService.Current.AudioInputDeviceId);
        Assert.Equal(11_025, settingsService.Current.AudioInputSampleRate);
        Assert.Equal(8, settingsService.Current.AudioInputBitsPerSample);
    }

    [Fact]
    public void SettingsViewModel_PortAssignments_LoadsLegacyFallbackAndGlobalOverrides()
    {
        UserSettings legacy = new() { ControllerSlotIndex = 2 };
        InMemoryUserSettingsService legacyService = new(legacy);
        using SettingsViewModel legacyVm = CreateViewModel(legacyService, new FakeAudioDeviceService(), new FakeGamepadInputService());

        Assert.Equal(4, legacyVm.PortAssignments.Count);
        Assert.Equal(2, legacyVm.PortAssignments[0].SelectedSlotIndex);
        Assert.Equal(-1, legacyVm.PortAssignments[1].SelectedSlotIndex);
        Assert.Equal(-1, legacyVm.PortAssignments[2].SelectedSlotIndex);
        Assert.Equal(-1, legacyVm.PortAssignments[3].SelectedSlotIndex);
        Assert.False(legacyVm.HasUnsavedChanges);

        UserSettings global = new()
        {
            ControllerSlotIndex = 0,
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                [GamepadBindingEvaluator.GlobalAssignmentKey] =
                [
                    new GamepadPortAssignment(1, 3),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        };
        InMemoryUserSettingsService globalService = new(global);
        using SettingsViewModel globalVm = CreateViewModel(globalService, new FakeAudioDeviceService(), new FakeGamepadInputService());

        Assert.Equal(3, globalVm.PortAssignments[0].SelectedSlotIndex);
        Assert.Equal(1, globalVm.PortAssignments[1].SelectedSlotIndex);
        Assert.Equal(-1, globalVm.PortAssignments[2].SelectedSlotIndex);
        Assert.Equal(-1, globalVm.PortAssignments[3].SelectedSlotIndex);
        Assert.False(globalVm.HasUnsavedChanges);
    }

    [Fact]
    public async Task SettingsViewModel_PortAssignments_PersistsGlobalWhilePreservingMachineOverridesAndSupportsRevert()
    {
        List<GamepadPortAssignment> c64Override = [new GamepadPortAssignment(1, 3), new GamepadPortAssignment(2, 2)];
        UserSettings initial = new()
        {
            ControllerSlotIndex = 0,
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["c64"] = c64Override
            }
        };
        InMemoryUserSettingsService settingsService = new(initial);
        using SettingsViewModel vm = CreateViewModel(settingsService, new FakeAudioDeviceService(), new FakeGamepadInputService());

        vm.PortAssignments[0].SelectedSlotIndex = 1;
        vm.PortAssignments[1].SelectedSlotIndex = 0;
        Assert.True(vm.HasUnsavedChanges);

        await vm.SaveCommand.ExecuteAsync(null);
        Assert.False(vm.HasUnsavedChanges);

        List<GamepadPortAssignment> savedGlobal = settingsService.Current.ControllerPortAssignments[GamepadBindingEvaluator.GlobalAssignmentKey];
        Assert.Equal(4, savedGlobal.Count);
        Assert.Equal(1, savedGlobal[0].SlotIndex);
        Assert.Equal(0, savedGlobal[1].SlotIndex);
        Assert.Equal(-1, savedGlobal[2].SlotIndex);
        Assert.Equal(-1, savedGlobal[3].SlotIndex);
        Assert.Same(c64Override, settingsService.Current.ControllerPortAssignments["c64"]);

        // Change Port 3 and revert
        vm.PortAssignments[2].SelectedSlotIndex = 2;
        Assert.True(vm.HasUnsavedChanges);
        vm.RevertCommand.Execute(null);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal(-1, vm.PortAssignments[2].SelectedSlotIndex);
        Assert.Equal(1, vm.PortAssignments[0].SelectedSlotIndex);
        Assert.Equal(0, vm.PortAssignments[1].SelectedSlotIndex);
    }
}
