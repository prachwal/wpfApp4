using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

public sealed class ZxSpectrumViewModelTests
{
    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }

    private sealed class StubUserSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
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

    private sealed class StubNavigationService : INavigationService
    {
        public ViewModelBase? CurrentViewModel => null;
        public bool CanGoBack => false;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<ViewModelBase>? CurrentViewModelChanged { add { } remove { } }
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase { }
        public void NavigateTo(Type viewModelType) { }
        public Task<bool> NavigateToAsync<TViewModel>(object? parameter = null) where TViewModel : ViewModelBase => Task.FromResult(true);
        public Task<bool> NavigateToAsync(Type viewModelType, object? parameter = null) => Task.FromResult(true);
        public Task<bool> GoBackAsync() => Task.FromResult(false);
    }

    private sealed class StubCommandRegistry : ICommandRegistry
    {
        public List<CommandPaletteItem> Items { get; } = [];
        public IReadOnlyList<CommandPaletteItem> Commands => Items;
        public void Register(CommandPaletteItem item) => Items.Add(item);
        public bool Unregister(string id) => Items.RemoveAll(x => x.Id == id) > 0;
        public bool TryExecute(string id) => false;
        public IReadOnlyList<CommandPaletteItem> Search(string? query) => Items;
    }

    private sealed class FakeGamepadInputService : IGamepadInputService
    {
        public GamepadState NextState { get; set; } = new(false, 0, GamepadButtons.None, 0, 0, 0, 0, 0, 0);

        public GamepadState GetState(int slotIndex, double deadzone = 0.12) => NextState;

        public IReadOnlyList<int> GetConnectedSlots() => NextState.IsConnected ? [NextState.SlotIndex] : [];

        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => true;
    }

    [Fact]
    public void ZxSpectrumModule_RegistersServicesNavigationAndCommands()
    {
        ZxSpectrumModule module = new();
        Assert.Equal("zxspectrum", module.Id);
        Assert.Equal("ZX Spectrum", module.Name);
        Assert.Equal(60, module.Order);

        IReadOnlyList<ModuleNavigationDescriptor> nav = module.GetNavigationItems();
        Assert.Single(nav);
        Assert.Equal("Nav_ZxSpectrum", nav[0].LabelKey);
        Assert.Equal("\uE7F8", nav[0].Glyph);
        Assert.Equal(typeof(ZxSpectrumViewModel), nav[0].ViewModelType);

        IReadOnlyList<Uri> resources = module.GetResourceDictionaryUris();
        Assert.Single(resources);
        Assert.Equal(
            "pack://application:,,,/WpfApp4.Modules.ZxSpectrum;component/Resources/ZxSpectrumTemplates.xaml",
            resources[0].OriginalString);

        ServiceCollection services = new();
        IConfiguration config = new ConfigurationBuilder().Build();
        services.AddSingleton<IUserSettingsService, StubUserSettingsService>();
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        services.AddSingleton<INavigationService, StubNavigationService>();
        module.RegisterServices(services, config);

        using ServiceProvider sp = services.BuildServiceProvider();
        ZxSpectrumViewModel vm = sp.GetRequiredService<ZxSpectrumViewModel>();
        IEmulatorRuntimeController controller = sp.GetRequiredService<IEmulatorRuntimeController>();
        Assert.Same(vm, controller);

        StubCommandRegistry commands = new();
        module.RegisterCommands(commands, sp);
        Assert.Single(commands.Items);
        Assert.Equal("nav.zxspectrum", commands.Items[0].Id);
        Assert.Equal("Ctrl+0", commands.Items[0].ShortcutGesture);
    }

    [Theory]
    [InlineData("zx48")]
    [InlineData("zx128")]
    [InlineData("zxplus2")]
    [InlineData("zxplus3")]
    public void ZxSpectrumEmulatorSession_BootsAndRendersNonUniformUlaRaster_WhenRomPresent(string modelId)
    {
        ZxSpectrumModel model = ZxSpectrumModel.FindById(modelId)!;
        ZxSpectrumEmulatorSession session = new();
        session.Reconfigure(model);

        if (!session.HasValidRoms)
        {
            Assert.Equal("Missing ROMs", session.RomSourceDescription);
            Assert.False(session.EnsureInitialized());
            return;
        }

        Assert.True(session.EnsureInitialized());
        Assert.True(session.IsInitialized);
        Assert.Equal(model.RomFileName, session.RomSourceDescription);

        for (int i = 0; i < 60; i++)
        {
            _ = session.StepAndPublishFrame();
        }

        long version = -1;
        uint[] pixels = [];
        Assert.True(session.TryCopyPublishedFrame(ref version, ref pixels, out int width, out int height));
        Assert.Equal(ZxSpectrumEmulatorSession.FrameWidth, width);
        Assert.Equal(ZxSpectrumEmulatorSession.FrameHeight, height);
        Assert.Equal(width * height, pixels.Length);
        Assert.True(session.TotalCycles >= model.FrameTStates);

        // Verify non-uniform ULA raster output (copyright / menu text rendered against paper/border)
        uint firstPixel = pixels[0];
        bool hasNonUniformPixels = Array.Exists(pixels, p => p != firstPixel);
        Assert.True(hasNonUniformPixels, $"Expected non-uniform ULA raster output for {model.DisplayName}.");

        short[] pcm = new short[882];
        int read = session.ReadAudioSamples(pcm);
        Assert.True(read > 0);
    }

    [Fact]
    public void ZxSpectrumEmulatorSession_LoadsAndControlsTapeLifecycle()
    {
        ZxSpectrumEmulatorSession session = new();
        if (!session.HasValidRoms)
        {
            return;
        }

        Assert.True(session.EnsureInitialized());

        string? sampleDir = SampleDirectoryLocator.Resolve("zxspectrum");
        string? tapPath = sampleDir is not null ? Path.Combine(sampleDir, "testram.tap") : null;
        bool loaded = tapPath is not null && File.Exists(tapPath)
            ? session.LoadTape(tapPath)
            : session.LoadTapeBytes("synthetic.tap", CreateSyntheticTap());

        Assert.True(loaded);
        ZxTapeState initialState = session.GetTapeState();
        Assert.True(initialState.HasTape);
        Assert.False(initialState.IsPlaying);
        Assert.False(string.IsNullOrWhiteSpace(initialState.TapeName));
        Assert.Equal(0.0, initialState.ProgressPercent);

        Assert.True(session.TapePlay());
        Assert.True(session.GetTapeState().IsPlaying);

        for (int i = 0; i < 5; i++)
        {
            _ = session.StepAndPublishFrame();
        }

        ZxTapeState playingState = session.GetTapeState();
        Assert.True(playingState.ProgressPercent > 0.0);

        Assert.True(session.TapeStop());
        Assert.False(session.GetTapeState().IsPlaying);

        Assert.True(session.TapeRewind());
        ZxTapeState rewoundState = session.GetTapeState();
        Assert.False(rewoundState.IsPlaying);
        Assert.Equal(0.0, rewoundState.ProgressPercent);

        Assert.True(session.TapeEject());
        ZxTapeState ejectedState = session.GetTapeState();
        Assert.False(ejectedState.HasTape);
        Assert.False(ejectedState.IsPlaying);
        Assert.Null(session.MountedTapePath);
    }

    [Fact]
    public void ZxControllerViewModel_MapsFakeGamepadOntoKempstonPort1()
    {
        ZxSpectrumEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        FakeGamepadInputService gamepad = new();
        using ZxSpectrumViewModel vm = new(session, settings, loc, gamepad);

        Assert.Equal([1], vm.Controller.AvailablePorts);
        Assert.Equal(1, vm.Controller.SelectedPort);
        Assert.False(vm.Controller.IsGamepadConnected);

        bool initialized = session.EnsureInitialized();
        if (initialized)
        {
            session.SetJoystick(1, JoystickButtons.Left);
            Assert.Equal(JoystickButtons.Left, session.GetJoystick(1));
        }

        gamepad.NextState = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        vm.Controller.PollAndApply();

        Assert.True(vm.Controller.IsGamepadConnected);
        Assert.True(vm.Controller.UpActive);
        Assert.False(vm.Controller.DownActive);
        Assert.False(vm.Controller.LeftActive);
        Assert.False(vm.Controller.RightActive);
        Assert.True(vm.Controller.FireActive);
        if (initialized)
        {
            Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystick(1));
        }

        gamepad.NextState = new GamepadState(true, 0, GamepadButtons.A, 0, 0, 0.8, 0, 0, 0);
        vm.Controller.PollAndApply();

        Assert.False(vm.Controller.UpActive);
        Assert.True(vm.Controller.RightActive);
        Assert.True(vm.Controller.FireActive);
        if (initialized)
        {
            Assert.Equal(JoystickButtons.Right | JoystickButtons.Fire, session.GetJoystick(1));
        }

        gamepad.NextState = new GamepadState(false, 0, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        vm.Controller.PollAndApply();

        Assert.False(vm.Controller.IsGamepadConnected);
        Assert.False(vm.Controller.RightActive);
        Assert.False(vm.Controller.FireActive);
        if (initialized)
        {
            Assert.Equal(JoystickButtons.None, session.GetJoystick(1));
        }
    }

    [Fact]
    public void ZxSpectrumViewModel_PowerAndRuntimeControllerLifecycle_TransitionsCleanly()
    {
        ZxSpectrumEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using ZxSpectrumViewModel vm = new(session, settings, loc);

        Assert.Equal("zxspectrum", vm.MachineId);
        Assert.True(vm.IsPoweredOn);
        Assert.True(vm.GetStatus().IsPoweredOn);
        Assert.False(vm.InsertDisk("dummy.dsk"));
        Assert.False(vm.EjectDisk());

        Assert.True(vm.Start());
        Assert.True(vm.IsRunning);

        Assert.True(vm.Stop());
        Assert.False(vm.IsRunning);
        Assert.True(vm.IsPoweredOn);

        Assert.True(vm.Start());
        Assert.True(vm.IsRunning);

        Assert.True(vm.PowerOff());
        Assert.False(vm.IsPoweredOn);
        Assert.False(vm.IsRunning);
        Assert.Null(vm.ScreenImage);
        Assert.False(vm.GetStatus().IsPoweredOn);
        Assert.False(vm.Reset());
        Assert.True(vm.Stop());
        Assert.False(vm.IsPoweredOn);

        Assert.True(vm.PowerOn());
        Assert.True(vm.IsPoweredOn);
        Assert.True(vm.IsRunning);
        Assert.True(vm.GetStatus().IsPoweredOn);
        Assert.True(vm.Reset());

        if (session.HasValidRoms)
        {
            Assert.True(vm.SendText("PRINT 2+2\r"));
            vm.CommandInputText = "BORDER 2";
            vm.SendCommandTextCommand.Execute(null);
            Assert.Equal(string.Empty, vm.CommandInputText);

            vm.StepSingleFrameForTest();
            Assert.False(vm.TapeControl("unknown"));
        }
    }

    [Fact]
    public void ZxSpectrumViewModel_ModelSwitching_UpdatesRomAndAudioBadges()
    {
        Assert.Equal(4, ZxSpectrumEmulatorSession.AvailableModels.Count);
        Assert.Equal("zx48", ZxSpectrumEmulatorSession.AvailableModels[0].Id);
        Assert.Equal("zx128", ZxSpectrumEmulatorSession.AvailableModels[1].Id);
        Assert.Equal("zxplus2", ZxSpectrumEmulatorSession.AvailableModels[2].Id);
        Assert.Equal("zxplus3", ZxSpectrumEmulatorSession.AvailableModels[3].Id);

        ZxSpectrumEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using ZxSpectrumViewModel vm = new(session, settings, loc);

        Assert.Same(ZxSpectrumEmulatorSession.AvailableModels, vm.AvailableModels);
        Assert.Equal(ZxSpectrumModel.Spectrum48, vm.SelectedModel);
        Assert.Equal("Beeper • 80%", vm.AudioBadgeText);

        if (!session.HasValidRoms)
        {
            Assert.Equal("ROM: Missing ROMs", vm.RomBadgeText);
            return;
        }

        Assert.Equal("ROM: zx-spectrum.rom", vm.RomBadgeText);

        vm.SelectedModel = ZxSpectrumModel.Spectrum128;
        Assert.Equal(ZxSpectrumModel.Spectrum128, session.SelectedModel);
        Assert.Equal("ROM: zx-spectrum128.rom", vm.RomBadgeText);
        Assert.Equal("AY + Beeper • 80%", vm.AudioBadgeText);

        vm.SelectedModel = ZxSpectrumModel.SpectrumPlus2;
        Assert.Equal(ZxSpectrumModel.SpectrumPlus2, session.SelectedModel);
        Assert.Equal("ROM: zx-spectrum-plus2.rom", vm.RomBadgeText);
        Assert.Equal("AY + Beeper • 80%", vm.AudioBadgeText);

        vm.SelectedModel = ZxSpectrumModel.SpectrumPlus3;
        Assert.Equal(ZxSpectrumModel.SpectrumPlus3, session.SelectedModel);
        Assert.Equal("ROM: zx-spectrum-plus3.rom", vm.RomBadgeText);
        Assert.Equal("AY + Beeper • 80%", vm.AudioBadgeText);

        vm.SelectedModel = ZxSpectrumModel.Spectrum48;
        Assert.Equal("ROM: zx-spectrum.rom", vm.RomBadgeText);
        Assert.Equal("Beeper • 80%", vm.AudioBadgeText);
    }

    [Fact]
    public async Task WinMmZxAudioPlayer_ResolvesDevicesScalesVolumeAndSyncsWithSettings()
    {
        Assert.Equal(WinMmZxAudioPlayer.WaveMapper, WinMmZxAudioPlayer.ResolveDeviceId(IAudioDeviceService.DefaultDeviceId));
        Assert.Equal(WinMmZxAudioPlayer.WaveMapper, WinMmZxAudioPlayer.ResolveDeviceId(null));
        Assert.Equal(2u, WinMmZxAudioPlayer.ResolveDeviceId("winmm:2"));
        Assert.Equal(WinMmZxAudioPlayer.WaveMapper, WinMmZxAudioPlayer.ResolveDeviceId("unknown"));

        short[] samples = [10_000, -10_000, 2_000];
        WinMmZxAudioPlayer.ApplyVolume(samples, volumePercent: 50, muted: false);
        Assert.Equal(5_000, samples[0]);
        Assert.Equal(-5_000, samples[1]);
        Assert.Equal(1_000, samples[2]);

        WinMmZxAudioPlayer.ApplyVolume(samples, volumePercent: 80, muted: true);
        Assert.All(samples, s => Assert.Equal(0, s));

        ZxSpectrumEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using ZxSpectrumViewModel vm = new(session, settings, loc);

        Assert.Equal("Beeper • 80%", vm.AudioBadgeText);

        await settings.SaveAsync(settings.Current with { AudioDeviceId = "winmm:1", AudioVolumePercent = 40, AudioMuted = false });
        Assert.Equal("Beeper • 40%", vm.AudioBadgeText);

        await settings.SaveAsync(settings.Current with { AudioMuted = true });
        Assert.Equal("Beeper • Muted", vm.AudioBadgeText);
    }

    [Fact]
    public void ZxSpectrumViewModel_CaptureDisplayOptionsAndProfilePersistence_WorkCorrectly()
    {
        ZxSpectrumEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using ZxSpectrumViewModel vm = new(session, settings, loc);

        IEmulatorDisplayOptions displayOptions = vm;
        Assert.Equal(MonitorPhosphorMode.Color, displayOptions.PhosphorMode);
        Assert.False(displayOptions.ShowScanlines);
        Assert.Equal(4, vm.AvailablePhosphorModes.Count);

        displayOptions.PhosphorMode = MonitorPhosphorMode.Amber;
        displayOptions.ShowScanlines = true;
        Assert.Equal(MonitorPhosphorMode.Amber, vm.PhosphorMode);
        Assert.True(vm.ShowScanlines);

        IEmulatorProfileSelector profileSelector = vm;
        Assert.Equal("zx48", profileSelector.SelectedProfileId);
        Assert.Equal(ZxSpectrumEmulatorSession.AvailableModels.Select(m => m.Id), profileSelector.AvailableProfileIds);
        Assert.False(profileSelector.SelectProfile("missing-profile"));
        Assert.True(profileSelector.SelectProfile("zx128"));
        Assert.Equal("zx128", profileSelector.SelectedProfileId);
        Assert.Equal("zx128", session.SelectedModel.Id);
        Assert.True(settings.Current.MachineProfiles.TryGetValue("zxspectrum", out string? persistedId));
        Assert.Equal("zx128", persistedId);

        ZxSpectrumEmulatorSession restoredSession = new();
        using ZxSpectrumViewModel restoredVm = new(restoredSession, settings, loc);
        Assert.Equal("zx128", restoredVm.SelectedProfileId);
        Assert.Equal("zx128", restoredSession.SelectedModel.Id);

        IEmulatorCaptureController capture = vm;
        Assert.False(capture.IsRecordingWav);
        Assert.False(capture.SaveScreenshotToFile(string.Empty));

        string tempDir = Path.Combine(Path.GetTempPath(), $"wpfapp4-zx-capture-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string wavPath = Path.Combine(tempDir, "capture.wav");
            Assert.True(capture.StartWavRecording(wavPath));
            Assert.True(capture.IsRecordingWav);

            if (session.HasValidRoms)
            {
                vm.StepSingleFrameForTest();
                short[] pcm = new short[882];
                _ = session.ReadAudioSamples(pcm);
            }

            string? stoppedPath = capture.StopWavRecording();
            Assert.Equal(Path.GetFullPath(wavPath), stoppedPath);
            Assert.False(capture.IsRecordingWav);
            Assert.True(File.Exists(wavPath));
            byte[] wavBytes = File.ReadAllBytes(wavPath);
            Assert.True(wavBytes.Length >= 44);
            Assert.Equal("RIFF"u8.ToArray(), wavBytes[..4]);
            Assert.Equal("WAVE"u8.ToArray(), wavBytes[8..12]);

            if (session.HasValidRoms)
            {
                vm.StepSingleFrameForTest();
                string pngPath = Path.Combine(tempDir, "frame.png");
                Assert.True(capture.SaveScreenshotToFile(pngPath));
                Assert.True(capture.SaveScreenshotToFile(pngPath));
                Assert.True(File.Exists(pngPath));
                byte[] pngBytes = File.ReadAllBytes(pngPath);
                Assert.True(pngBytes.Length > 8);
                Assert.Equal([0x89, 0x50, 0x4E, 0x47], pngBytes[..4]);
            }
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static byte[] CreateSyntheticTap()
    {
        // Standard 19-byte ZX Spectrum BASIC header block (length 19 + flag 0x00 + 17 bytes + checksum)
        byte[] payload = new byte[19];
        payload[0] = 0x00; // Header flag
        payload[1] = 0x00; // Program
        byte[] name = "TEST      "u8.ToArray();
        Array.Copy(name, 0, payload, 2, 10);
        byte checksum = 0;
        for (int i = 0; i < 18; i++)
        {
            checksum ^= payload[i];
        }

        payload[18] = checksum;

        byte[] tap = new byte[2 + payload.Length];
        tap[0] = (byte)(payload.Length & 0xFF);
        tap[1] = (byte)(payload.Length >> 8);
        Array.Copy(payload, 0, tap, 2, payload.Length);
        return tap;
    }
}
