using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Cpc;
using WpfApp4.Modules.Amstrad.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Amstrad.Tests;

public sealed class AmstradViewModelTests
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
    public void CpcEmulatorSession_StepsFramesPublishesRasterAndAppliesGreenMonitor()
    {
        CpcEmulatorSession session = new();
        if (!session.HasValidRoms)
        {
            Assert.Equal("Missing ROMs", session.RomSourceDescription);
            Assert.False(session.EnsureInitialized());
            return;
        }

        Assert.True(session.EnsureInitialized());
        Assert.True(session.IsInitialized);

        for (int i = 0; i < 60; i++)
        {
            _ = session.StepAndPublishFrame();
        }

        long version = -1;
        uint[] pixels = [];
        Assert.True(session.TryCopyPublishedFrame(ref version, ref pixels, out int width, out int height));
        Assert.Equal(CpcEmulatorSession.FrameWidth, width);
        Assert.Equal(CpcEmulatorSession.FrameHeight, height);
        Assert.Equal(width * height, pixels.Length);
        Assert.True(session.TotalCycles >= 60L * CpcEmulatorSession.CyclesPer50HzFrame);

        string screenText = session.ReadScreenText();
        Assert.Contains("Amstrad", screenText, StringComparison.OrdinalIgnoreCase);

        // Enable GT65 green monochrome filter and verify green channel dominance
        session.GreenMonitor = true;
        Assert.True(session.TryCopyPublishedFrame(ref version, ref pixels, out _, out _));
        foreach (uint pixel in pixels)
        {
            byte b = (byte)(pixel & 0xFF);
            byte g = (byte)((pixel >> 8) & 0xFF);
            byte r = (byte)((pixel >> 16) & 0xFF);
            Assert.True(g >= r && g >= b);
        }

        short[] pcm = new short[882];
        int read = session.ReadAudioSamples(pcm);
        Assert.True(read > 0);
    }

    [Fact]
    public void CpcEmulatorSession_ReconfiguresBetween6128And464()
    {
        CpcEmulatorSession session = new();
        if (!session.HasValidRoms)
        {
            Assert.Equal("Missing ROMs", session.RomSourceDescription);
            return;
        }

        session.Reconfigure(CpcModel.Cpc464);
        Assert.Equal(CpcModel.Cpc464, session.Model);
        Assert.True(session.IsInitialized);
        Assert.Contains("cpc464.rom", session.RomSourceDescription, StringComparison.OrdinalIgnoreCase);

        // 464 without DDI-1 has no floppy controller
        Assert.False(session.InsertDisk("nonexistent.dsk"));

        session.Reconfigure(CpcModel.Cpc6128);
        Assert.Equal(CpcModel.Cpc6128, session.Model);
        Assert.Contains("cpc6128.rom", session.RomSourceDescription, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WinMmCpcAudioPlayer_ResolvesDevicesScalesVolumeAndSyncsWithSettings()
    {
        Assert.Equal(WinMmCpcAudioPlayer.WaveMapper, WinMmCpcAudioPlayer.ResolveDeviceId(IAudioDeviceService.DefaultDeviceId));
        Assert.Equal(WinMmCpcAudioPlayer.WaveMapper, WinMmCpcAudioPlayer.ResolveDeviceId(null));
        Assert.Equal(3u, WinMmCpcAudioPlayer.ResolveDeviceId("winmm:3"));
        Assert.Equal(WinMmCpcAudioPlayer.WaveMapper, WinMmCpcAudioPlayer.ResolveDeviceId("unknown"));

        short[] samples = [10_000, -10_000, 2_000];
        WinMmCpcAudioPlayer.ApplyVolume(samples, volumePercent: 50, muted: false);
        Assert.Equal(5_000, samples[0]);
        Assert.Equal(-5_000, samples[1]);
        Assert.Equal(1_000, samples[2]);

        WinMmCpcAudioPlayer.ApplyVolume(samples, volumePercent: 80, muted: true);
        Assert.All(samples, s => Assert.Equal(0, s));

        CpcEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using AmstradViewModel vm = new(session, settings, loc);

        Assert.Equal("AY • 80%", vm.AudioBadgeText);

        await settings.SaveAsync(settings.Current with { AudioDeviceId = "winmm:1", AudioVolumePercent = 35, AudioMuted = false });
        Assert.Equal("AY • 35%", vm.AudioBadgeText);

        await settings.SaveAsync(settings.Current with { AudioMuted = true });
        Assert.Equal("AY • Muted", vm.AudioBadgeText);
    }

    [Fact]
    public void AmstradViewModel_RuntimeController_HandlesDiskTapeAndCommands()
    {
        CpcEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using AmstradViewModel vm = new(session, settings, loc);

        Assert.Equal("amstrad", vm.MachineId);
        Assert.Equal(CpcModel.Cpc6128, vm.SelectedModel);
        Assert.Equal(AmstradViewModel.SpeedRealtime, vm.SelectedSpeedMode);

        vm.SelectedSpeedMode = AmstradViewModel.SpeedUnlimited;
        Assert.Equal(AmstradViewModel.SpeedUnlimited, vm.SelectedSpeedMode);
        vm.SelectedSpeedMode = AmstradViewModel.SpeedRealtime;

        vm.GreenMonitor = true;
        Assert.True(session.GreenMonitor);
        vm.GreenMonitor = false;
        Assert.False(session.GreenMonitor);

        if (!session.HasValidRoms)
        {
            Assert.Equal("ROM: Missing ROMs", vm.RomBadgeText);
            return;
        }

        string? sampleDir = SampleDirectoryLocator.Resolve("amstrad");
        if (sampleDir is not null)
        {
            string dskPath = Path.Combine(sampleDir, "6128SP_1.DSK");
            if (File.Exists(dskPath))
            {
                Assert.True(vm.InsertDisk(dskPath));
                Assert.True(vm.HasDiskInserted);
                Assert.Equal("6128SP_1.DSK", vm.MountedDiskName);
                Assert.Equal(dskPath, vm.GetStatus().MountedDiskPath);

                Assert.True(vm.EjectDisk());
                Assert.False(vm.HasDiskInserted);
                Assert.Null(vm.GetStatus().MountedDiskPath);
            }

            string cdtPath = Path.Combine(sampleDir, "AmstradDiag.cdt");
            if (File.Exists(cdtPath))
            {
                Assert.True(vm.LoadTape(cdtPath));
                Assert.True(vm.HasTapeLoaded);
                Assert.Equal("AmstradDiag.cdt", vm.MountedTapeName);
                Assert.Equal(cdtPath, vm.GetStatus().MountedTapePath);

                Assert.True(vm.TapeControl("play"));
                Assert.Equal("Playing", vm.TapeStatus);
                Assert.True(vm.TapeControl("stop"));
                Assert.Equal("Stopped", vm.TapeStatus);
                Assert.True(vm.TapeControl("rewind"));
                Assert.False(vm.TapeControl("invalid"));
                Assert.True(vm.TapeControl("eject"));
                Assert.False(vm.HasTapeLoaded);
            }
        }

        vm.CommandInputText = "PRINT 2+2";
        vm.SendCommandTextCommand.Execute(null);
        Assert.Equal(string.Empty, vm.CommandInputText);

        Assert.True(vm.Reset());
    }

    [Fact]
    public void AmstradViewModel_BootsCpmOn6128Sp1Disk_WhenLocalRomsAndSampleDiskPresent()
    {
        CpcEmulatorSession session = new();
        string? sampleDir = SampleDirectoryLocator.Resolve("amstrad");
        string? dskPath = sampleDir is not null ? Path.Combine(sampleDir, "6128SP_1.DSK") : null;
        if (!session.HasValidRoms || dskPath is null || !File.Exists(dskPath))
        {
            return;
        }

        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using AmstradViewModel vm = new(session, settings, loc);

        // Boot CPC 6128 firmware to BASIC Ready prompt
        for (int i = 0; i < 80; i++)
        {
            vm.StepSingleFrameForTest();
        }

        string? initialScreen = vm.GetStatus().ScreenText;
        Assert.NotNull(initialScreen);
        Assert.Contains("Ready", initialScreen, StringComparison.OrdinalIgnoreCase);

        // Insert 6128SP_1.DSK and boot CP/M via |CPM
        Assert.True(vm.InsertDisk(dskPath));
        vm.BootCpmCommand.Execute(null);

        string? cpmScreen = null;
        bool bootedCpm = false;
        for (int i = 0; i < 300; i++)
        {
            vm.StepSingleFrameForTest();
            cpmScreen = vm.GetStatus().ScreenText;
            if (!string.IsNullOrEmpty(cpmScreen)
                && (cpmScreen.Contains("A>", StringComparison.Ordinal)
                    || cpmScreen.Contains("CP/M", StringComparison.OrdinalIgnoreCase)))
            {
                bootedCpm = true;
                break;
            }
        }

        Assert.True(bootedCpm, $"Expected CP/M prompt or banner on screen, got:\n{cpmScreen}");
    }

    [Fact]
    public void AmstradModule_RegistersServicesNavigationAndCommands()
    {
        AmstradModule module = new();
        Assert.Equal("amstrad", module.Id);
        Assert.Equal("Amstrad CPC", module.Name);
        Assert.Equal(58, module.Order);

        IReadOnlyList<ModuleNavigationDescriptor> nav = module.GetNavigationItems();
        Assert.Single(nav);
        Assert.Equal("Nav_Amstrad", nav[0].LabelKey);
        Assert.Equal("\uE7F8", nav[0].Glyph);
        Assert.Equal(typeof(AmstradViewModel), nav[0].ViewModelType);

        Assert.Single(module.GetResourceDictionaryUris());

        ServiceCollection services = new();
        IConfiguration config = new ConfigurationBuilder().Build();
        services.AddSingleton<IUserSettingsService, StubUserSettingsService>();
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        services.AddSingleton<INavigationService, StubNavigationService>();
        module.RegisterServices(services, config);

        using ServiceProvider sp = services.BuildServiceProvider();
        AmstradViewModel vm = sp.GetRequiredService<AmstradViewModel>();
        IEmulatorRuntimeController controller = sp.GetRequiredService<IEmulatorRuntimeController>();
        Assert.Same(vm, controller);

        StubCommandRegistry commands = new();
        module.RegisterCommands(commands, sp);
        Assert.Single(commands.Items);
        Assert.Equal("nav.amstrad", commands.Items[0].Id);
        Assert.Equal("Ctrl+8", commands.Items[0].ShortcutGesture);
    }

    [Fact]
    public void AmstradViewModel_MediaVisibilityProperties_MatchSelectedCpcProfile()
    {
        CpcEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using AmstradViewModel vm = new(session, settings, loc);

        Assert.Equal(CpcModel.Cpc6128, vm.SelectedModel);
        Assert.True(vm.HasFloppyDrive);
        Assert.False(vm.HasTapeDeck);

        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.SelectedModel = CpcModel.Cpc464;
        Assert.False(vm.HasFloppyDrive);
        Assert.True(vm.HasTapeDeck);
        Assert.Contains(nameof(AmstradViewModel.HasFloppyDrive), changed);
        Assert.Contains(nameof(AmstradViewModel.HasTapeDeck), changed);

        changed.Clear();
        vm.SelectedModel = CpcModel.Cpc6128;
        Assert.True(vm.HasFloppyDrive);
        Assert.False(vm.HasTapeDeck);
        Assert.Contains(nameof(AmstradViewModel.HasFloppyDrive), changed);
        Assert.Contains(nameof(AmstradViewModel.HasTapeDeck), changed);
    }

    [Fact]
    public void CpcBus_SupportsTwoJoystickPortsOnMatrixRows9And6()
    {
        CpcMemory memory = new(new byte[0x8000], 128);
        CpcKeyboard keyboard = new();
        CpcBus bus = new(memory, keyboard);

        Assert.Equal(2, bus.JoystickPorts);
        Assert.Equal(JoystickButtons.None, bus.GetJoystick(1));
        Assert.Equal(JoystickButtons.None, bus.GetJoystick(2));

        bus.SetJoystick(1, JoystickButtons.Up | JoystickButtons.Fire);
        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, bus.GetJoystick(1));
        Assert.Equal(JoystickButtons.None, bus.GetJoystick(2));
        Assert.Equal((byte)(0xFF ^ 0x21), keyboard.ReadRow(9));
        Assert.Equal((byte)0xFF, keyboard.ReadRow(6));

        bus.SetJoystick(2, JoystickButtons.Down | JoystickButtons.Right | JoystickButtons.Fire);
        Assert.Equal(JoystickButtons.Down | JoystickButtons.Right | JoystickButtons.Fire, bus.GetJoystick(2));
        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, bus.GetJoystick(1));
        Assert.Equal((byte)(0xFF ^ 0x2A), keyboard.ReadRow(6));
        Assert.Equal((byte)(0xFF ^ 0x21), keyboard.ReadRow(9));

        _ = Assert.Throws<ArgumentOutOfRangeException>(() => bus.SetJoystick(0, JoystickButtons.None));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => bus.SetJoystick(3, JoystickButtons.None));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => bus.GetJoystick(0));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => bus.GetJoystick(3));
    }

    [Fact]
    public void AmstradControllerViewModel_MapsFakeGamepadOntoPort1AndPort2()
    {
        CpcEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        FakeGamepadInputService gamepad = new();
        using AmstradViewModel vm = new(session, settings, loc, gamepad);

        Assert.Equal([1, 2], vm.Controller.AvailablePorts);
        Assert.Equal(1, vm.Controller.SelectedPort);
        Assert.False(vm.Controller.IsGamepadConnected);

        bool initialized = session.EnsureInitialized();
        if (initialized)
        {
            session.SetJoystick(1, JoystickButtons.Left);
            session.SetJoystick(2, JoystickButtons.Down);
            Assert.Equal(JoystickButtons.Left, session.GetJoystick(1));
            Assert.Equal(JoystickButtons.Down, session.GetJoystick(2));
        }

        // Map gamepad input onto Port 1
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

        // Switching to Port 2 clears Port 1 and maps subsequent input onto Port 2
        vm.Controller.SelectedPort = 2;
        if (initialized)
        {
            Assert.Equal(JoystickButtons.None, session.GetJoystick(1));
        }

        gamepad.NextState = new GamepadState(true, 0, GamepadButtons.A, 0, 0, 0.8, 0, 0, 0);
        vm.Controller.PollAndApply();

        Assert.False(vm.Controller.UpActive);
        Assert.True(vm.Controller.RightActive);
        Assert.True(vm.Controller.FireActive);
        if (initialized)
        {
            Assert.Equal(JoystickButtons.Right | JoystickButtons.Fire, session.GetJoystick(2));
        }

        // Disconnecting clears active flags and Port 2 state
        gamepad.NextState = new GamepadState(false, 0, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        vm.Controller.PollAndApply();

        Assert.False(vm.Controller.IsGamepadConnected);
        Assert.False(vm.Controller.RightActive);
        Assert.False(vm.Controller.FireActive);
        if (initialized)
        {
            Assert.Equal(JoystickButtons.None, session.GetJoystick(2));
        }
    }

    [Fact]
    public void AmstradViewModel_PowerAndExecutionControls_TransitionStateCleanly()
    {
        CpcEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using AmstradViewModel vm = new(session, settings, loc);

        Assert.True(vm.IsPoweredOn);
        Assert.True(vm.GetStatus().IsPoweredOn);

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
    }

    [Fact]
    public async Task AmstradViewModel_Phase1Contracts_CaptureDisplayAndProfilePersistenceWork()
    {
        CpcEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using AmstradViewModel vm = new(session, settings, loc);

        IEmulatorCaptureController capture = vm;
        IEmulatorDisplayOptions display = vm;
        IEmulatorProfileSelector profiles = vm;

        // IEmulatorProfileSelector + persistence to UserSettings.MachineProfiles["amstrad"]
        Assert.Equal("cpc6128", profiles.SelectedProfileId);
        Assert.Equal(["cpc6128", "cpc464"], profiles.AvailableProfileIds);
        Assert.False(profiles.SelectProfile("invalid"));
        Assert.True(profiles.SelectProfile("cpc464"));
        Assert.Equal("cpc464", profiles.SelectedProfileId);
        await Task.Delay(20);
        Assert.True(settings.Current.MachineProfiles.TryGetValue("amstrad", out string? savedProfileId));
        Assert.Equal("cpc464", savedProfileId);

        // Restoring saved profile from UserSettings on construction
        CpcEmulatorSession restoredSession = new();
        using AmstradViewModel restoredVm = new(restoredSession, settings, loc);
        Assert.Equal("cpc464", restoredVm.SelectedProfileId);
        Assert.Equal(CpcModel.Cpc464, restoredSession.Model);

        // Switch back to cpc6128 for capture tests
        Assert.True(profiles.SelectProfile("cpc6128"));

        // IEmulatorDisplayOptions + GreenMonitor sync
        Assert.Equal(MonitorPhosphorMode.Color, display.PhosphorMode);
        Assert.False(vm.GreenMonitor);
        vm.GreenMonitor = true;
        Assert.Equal(MonitorPhosphorMode.Green, display.PhosphorMode);
        Assert.True(session.GreenMonitor);

        display.PhosphorMode = MonitorPhosphorMode.Amber;
        Assert.False(vm.GreenMonitor);
        Assert.False(session.GreenMonitor);
        display.ShowScanlines = true;
        Assert.True(display.ShowScanlines);

        if (!session.HasValidRoms)
        {
            return;
        }

        vm.StepSingleFrameForTest();

        string tempDir = Path.Combine(Path.GetTempPath(), $"WpfApp4CpcCap_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string pngPath = Path.Combine(tempDir, "cpc-amber.png");
            Assert.True(capture.SaveScreenshotToFile(pngPath));
            byte[] pngBytes = File.ReadAllBytes(pngPath);
            Assert.True(pngBytes.Length > 64);
            Assert.Equal(0x89, pngBytes[0]);

            string wavPath = Path.Combine(tempDir, "cpc-ay.wav");
            Assert.False(capture.IsRecordingWav);
            Assert.True(capture.StartWavRecording(wavPath));
            Assert.True(capture.IsRecordingWav);
            short[] pcm = new short[882];
            _ = session.ReadAudioSamples(pcm);
            string? stoppedPath = capture.StopWavRecording();
            Assert.False(capture.IsRecordingWav);
            Assert.Equal(Path.GetFullPath(wavPath), stoppedPath);
            Assert.True(File.ReadAllBytes(wavPath).Length > 44);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
