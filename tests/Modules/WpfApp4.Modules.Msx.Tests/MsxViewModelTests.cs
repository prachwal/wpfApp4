using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Msx.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Msx.Tests;

public sealed class MsxViewModelTests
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
    public void MsxEmulatorSession_StepsFramesPublishesRasterAndBootsMsxBasic()
    {
        MsxEmulatorSession session = new();
        if (!session.HasValidRoms)
        {
            Assert.Equal("Missing ROMs", session.RomSourceDescription);
            Assert.False(session.EnsureInitialized());
            return;
        }

        // Switch to Philips VG-8020 (BASIC + Disk) to verify MSX-BASIC boot prompt
        MsxBiosProfile vg8020Disk = MsxEmulatorSession.AvailableBiosProfiles.First(p => p.Id == "vg8020-disk");
        session.Reconfigure(vg8020Disk);
        Assert.True(session.EnsureInitialized());
        Assert.True(session.IsInitialized);

        string screenText = string.Empty;
        bool bootedBasic = false;
        bool sentDateConfirm = false;
        for (int i = 0; i < 400; i++)
        {
            _ = session.StepAndPublishFrame();
            screenText = session.ReadScreenText();
            if (!sentDateConfirm && screenText.Contains("Enter date", StringComparison.OrdinalIgnoreCase))
            {
                sentDateConfirm = true;
                session.TypeAscii("\r\r");
            }

            if (screenText.Contains("MSX", StringComparison.OrdinalIgnoreCase)
                && screenText.Contains("Ok", StringComparison.Ordinal))
            {
                bootedBasic = true;
                break;
            }
        }

        long version = -1;
        uint[] pixels = [];
        Assert.True(session.TryCopyPublishedFrame(ref version, ref pixels, out int width, out int height));
        Assert.Equal(MsxEmulatorSession.FrameWidth, width);
        Assert.Equal(MsxEmulatorSession.FrameHeight, height);
        Assert.Equal(width * height, pixels.Length);
        Assert.True(session.TotalCycles >= MsxEmulatorSession.CyclesPer60HzFrame);
        Assert.True(bootedBasic, $"Expected MSX-BASIC banner and 'Ok' prompt on screen, got:\n{screenText}");

        short[] pcm = new short[735];
        int read = session.ReadAudioSamples(pcm);
        Assert.True(read > 0);
    }

    [Fact]
    public async Task WinMmMsxAudioPlayer_ResolvesDevicesScalesVolumeAndSyncsWithSettings()
    {
        Assert.Equal(WinMmMsxAudioPlayer.WaveMapper, WinMmMsxAudioPlayer.ResolveDeviceId(IAudioDeviceService.DefaultDeviceId));
        Assert.Equal(WinMmMsxAudioPlayer.WaveMapper, WinMmMsxAudioPlayer.ResolveDeviceId(null));
        Assert.Equal(2u, WinMmMsxAudioPlayer.ResolveDeviceId("winmm:2"));
        Assert.Equal(WinMmMsxAudioPlayer.WaveMapper, WinMmMsxAudioPlayer.ResolveDeviceId("unknown"));

        short[] samples = [10_000, -10_000, 2_000];
        WinMmMsxAudioPlayer.ApplyVolume(samples, volumePercent: 50, muted: false);
        Assert.Equal(5_000, samples[0]);
        Assert.Equal(-5_000, samples[1]);
        Assert.Equal(1_000, samples[2]);

        WinMmMsxAudioPlayer.ApplyVolume(samples, volumePercent: 80, muted: true);
        Assert.All(samples, s => Assert.Equal(0, s));

        MsxEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using MsxViewModel vm = new(session, settings, loc);

        Assert.Equal("AY • 80%", vm.AudioBadgeText);

        await settings.SaveAsync(settings.Current with { AudioDeviceId = "winmm:1", AudioVolumePercent = 40, AudioMuted = false });
        Assert.Equal("AY • 40%", vm.AudioBadgeText);

        await settings.SaveAsync(settings.Current with { AudioMuted = true });
        Assert.Equal("AY • Muted", vm.AudioBadgeText);
    }

    [Fact]
    public void MsxViewModel_RuntimeController_HandlesDiskCartridgeAndCommands()
    {
        MsxEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using MsxViewModel vm = new(session, settings, loc);

        Assert.Equal("msx", vm.MachineId);
        Assert.Equal(MsxViewModel.SpeedRealtime, vm.SelectedSpeedMode);

        vm.SelectedSpeedMode = MsxViewModel.SpeedUnlimited;
        Assert.Equal(MsxViewModel.SpeedUnlimited, vm.SelectedSpeedMode);
        vm.SelectedSpeedMode = MsxViewModel.SpeedRealtime;

        Assert.False(vm.TapeControl("play"));
        Assert.False(vm.LoadTape("not-a-cartridge.cas"));

        if (!session.HasValidRoms)
        {
            Assert.Equal("ROM: Missing ROMs", vm.RomBadgeText);
            return;
        }

        string? sampleDir = SampleDirectoryLocator.Resolve("msx");
        if (sampleDir is not null)
        {
            string dskPath = Path.Combine(sampleDir, "MSX DOS.DSK");
            if (File.Exists(dskPath) && session.HasFloppyController)
            {
                Assert.True(vm.InsertDisk(dskPath));
                Assert.True(vm.HasDiskInserted);
                Assert.Equal("MSX DOS.DSK", vm.MountedDiskName);
                Assert.Equal(dskPath, vm.GetStatus().MountedDiskPath);

                Assert.True(vm.EjectDisk());
                Assert.False(vm.HasDiskInserted);
                Assert.Null(vm.GetStatus().MountedDiskPath);
            }

            string romPath = Path.Combine(sampleDir, "3D Tennis (1983) (Ascii) (J).rom");
            if (File.Exists(romPath))
            {
                Assert.True(vm.LoadTape(romPath));
                Assert.True(vm.HasCartridgeLoaded);
                Assert.Equal("3D Tennis (1983) (Ascii) (J)", vm.MountedCartridgeName);
                Assert.Equal(romPath, vm.GetStatus().MountedTapePath);

                vm.EjectCartridgeCommand.Execute(null);
                Assert.False(vm.HasCartridgeLoaded);
                Assert.Null(vm.GetStatus().MountedTapePath);
            }
        }

        vm.CommandInputText = "PRINT 2+2";
        vm.SendCommandTextCommand.Execute(null);
        Assert.Equal(string.Empty, vm.CommandInputText);

        Assert.True(vm.Reset());
    }

    [Fact]
    public void MsxViewModel_BootsMsxDosFromDisk_WhenLocalRomsAndSampleDiskPresent()
    {
        MsxEmulatorSession session = new();
        MsxBiosProfile vg8020Disk = MsxEmulatorSession.AvailableBiosProfiles.First(p => p.Id == "vg8020-disk");
        session.Reconfigure(vg8020Disk);
        string? sampleDir = SampleDirectoryLocator.Resolve("msx");
        string? dskPath = sampleDir is not null ? Path.Combine(sampleDir, "MSX DOS.DSK") : null;
        if (!session.HasValidRoms || !session.HasFloppyController || dskPath is null || !File.Exists(dskPath))
        {
            return;
        }

        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using MsxViewModel vm = new(session, settings, loc);

        Assert.True(vm.InsertDisk(dskPath));
        Assert.True(vm.Reset());

        string? dosScreen = null;
        bool bootedDos = false;
        for (int i = 0; i < 600; i++)
        {
            vm.StepSingleFrameForTest();
            dosScreen = vm.GetStatus().ScreenText;
            if (!string.IsNullOrEmpty(dosScreen)
                && (dosScreen.Contains("MSX-DOS", StringComparison.OrdinalIgnoreCase)
                    || dosScreen.Contains("A>", StringComparison.Ordinal)))
            {
                bootedDos = true;
                break;
            }
        }

        Assert.True(bootedDos, $"Expected MSX-DOS banner or A> prompt on screen, got:\n{dosScreen}");
    }

    [Fact]
    public void MsxViewModel_Loads3DTennisCartridge_WhenLocalRomsAndSampleRomPresent()
    {
        MsxEmulatorSession session = new();
        string? sampleDir = SampleDirectoryLocator.Resolve("msx");
        string? romPath = sampleDir is not null
            ? Path.Combine(sampleDir, "3D Tennis (1983) (Ascii) (J).rom")
            : null;
        if (!session.HasValidRoms || romPath is null || !File.Exists(romPath))
        {
            return;
        }

        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using MsxViewModel vm = new(session, settings, loc);

        Assert.True(vm.LoadCartridge(romPath));
        Assert.True(vm.HasCartridgeLoaded);
        Assert.Equal("3D Tennis (1983) (Ascii) (J)", vm.MountedCartridgeName);

        long version = -1;
        uint[] pixels = [];
        int width = 0;
        int height = 0;
        bool renderedNonBlack = false;
        for (int i = 0; i < 240; i++)
        {
            vm.StepSingleFrameForTest();
            if (session.TryCopyPublishedFrame(ref version, ref pixels, out width, out height)
                && Array.Exists(pixels, p => (p & 0x00FFFFFFu) != 0))
            {
                renderedNonBlack = true;
                break;
            }
        }

        Assert.Equal(MsxEmulatorSession.FrameWidth, width);
        Assert.Equal(MsxEmulatorSession.FrameHeight, height);
        Assert.True(renderedNonBlack, "Expected 3D Tennis cartridge to render non-black pixels on screen.");

        Assert.True(vm.EjectCartridge());
        Assert.False(vm.HasCartridgeLoaded);
    }

    [Fact]
    public void MsxModule_RegistersServicesNavigationAndCommands()
    {
        MsxModule module = new();
        Assert.Equal("msx", module.Id);
        Assert.Equal("MSX", module.Name);
        Assert.Equal(59, module.Order);

        IReadOnlyList<ModuleNavigationDescriptor> nav = module.GetNavigationItems();
        Assert.Single(nav);
        Assert.Equal("Nav_Msx", nav[0].LabelKey);
        Assert.Equal("\uE7F8", nav[0].Glyph);
        Assert.Equal(typeof(MsxViewModel), nav[0].ViewModelType);

        Assert.Single(module.GetResourceDictionaryUris());

        ServiceCollection services = new();
        IConfiguration config = new ConfigurationBuilder().Build();
        services.AddSingleton<IUserSettingsService, StubUserSettingsService>();
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        services.AddSingleton<INavigationService, StubNavigationService>();
        module.RegisterServices(services, config);

        using ServiceProvider sp = services.BuildServiceProvider();
        MsxViewModel vm = sp.GetRequiredService<MsxViewModel>();
        IEmulatorRuntimeController controller = sp.GetRequiredService<IEmulatorRuntimeController>();
        Assert.Same(vm, controller);

        StubCommandRegistry commands = new();
        module.RegisterCommands(commands, sp);
        Assert.Single(commands.Items);
        Assert.Equal("nav.msx", commands.Items[0].Id);
        Assert.Equal("Ctrl+9", commands.Items[0].ShortcutGesture);
    }

    [Fact]
    public void MsxControllerViewModel_MapsFakeGamepadOntoPort1AndPort2()
    {
        MsxEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        FakeGamepadInputService gamepad = new();
        using MsxViewModel vm = new(session, settings, loc, gamepad);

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
    public void MsxViewModel_BiosProfileSelection_DefaultsToCbiosWithLogoAndReconfiguresSession()
    {
        Assert.Equal(5, MsxEmulatorSession.AvailableBiosProfiles.Count);
        Assert.Equal("cbios", MsxEmulatorSession.AvailableBiosProfiles[0].Id);
        Assert.Equal("cbios_msx1_br.rom", MsxEmulatorSession.AvailableBiosProfiles[0].BiosFileName);
        Assert.Null(MsxEmulatorSession.AvailableBiosProfiles[0].DiskRomFileName);
        Assert.Equal("vg8020-disk", MsxEmulatorSession.AvailableBiosProfiles[1].Id);
        Assert.Equal("vg8020_basic-bios1.rom", MsxEmulatorSession.AvailableBiosProfiles[1].BiosFileName);
        Assert.Equal("cf-3300_disk.rom", MsxEmulatorSession.AvailableBiosProfiles[1].DiskRomFileName);
        Assert.Equal("vg8020", MsxEmulatorSession.AvailableBiosProfiles[2].Id);
        Assert.Equal("cf3300-disk", MsxEmulatorSession.AvailableBiosProfiles[3].Id);
        Assert.Equal("vg8010", MsxEmulatorSession.AvailableBiosProfiles[4].Id);

        MsxEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using MsxViewModel vm = new(session, settings, loc);

        Assert.Same(MsxEmulatorSession.AvailableBiosProfiles, vm.AvailableBiosProfiles);
        Assert.Equal("cbios", session.SelectedBiosProfile.Id);
        Assert.Equal(session.SelectedBiosProfile, vm.SelectedBiosProfile);

        if (!session.HasValidRoms)
        {
            return;
        }

        Assert.False(vm.HasFloppyController);
        Assert.True(
            vm.RomBadgeText is "ROM: cbios_msx1_br.rom" or "ROM: cbios_main_msx1_br.rom",
            $"Unexpected C-BIOS badge: {vm.RomBadgeText}");

        // Switch to Philips VG-8020 (BASIC + Disk)
        MsxBiosProfile vg8020Disk = MsxEmulatorSession.AvailableBiosProfiles[1];
        vm.SelectedBiosProfile = vg8020Disk;

        Assert.Equal(vg8020Disk, session.SelectedBiosProfile);
        Assert.True(session.HasFloppyController);
        Assert.True(vm.HasFloppyController);
        Assert.Equal("ROM: vg8020_basic-bios1.rom + cf-3300_disk.rom", vm.RomBadgeText);
        Assert.Equal(0, session.TotalCycles);

        // Switch to Philips VG-8020 (BASIC only, no disk ROM)
        MsxBiosProfile vg8020Basic = MsxEmulatorSession.AvailableBiosProfiles[2];
        vm.SelectedBiosProfile = vg8020Basic;

        Assert.Equal(vg8020Basic, session.SelectedBiosProfile);
        Assert.False(session.HasFloppyController);
        Assert.False(vm.HasFloppyController);
        Assert.Equal("ROM: vg8020_basic-bios1.rom", vm.RomBadgeText);
        Assert.Equal(0, session.TotalCycles);

        // Switch to Philips VG-8010 (no disk ROM)
        MsxBiosProfile vg8010 = MsxEmulatorSession.AvailableBiosProfiles[4];
        vm.SelectedBiosProfile = vg8010;

        Assert.Equal(vg8010, session.SelectedBiosProfile);
        Assert.False(session.HasFloppyController);
        Assert.False(vm.HasFloppyController);
        Assert.Equal("ROM: vg8010_basic-bios1.rom", vm.RomBadgeText);
        Assert.Equal(0, session.TotalCycles);

        // Switch to National CF-3300 + Disk
        MsxBiosProfile cf3300 = MsxEmulatorSession.AvailableBiosProfiles[3];
        vm.SelectedBiosProfile = cf3300;

        Assert.Equal(cf3300, session.SelectedBiosProfile);
        Assert.True(vm.HasFloppyController);
        Assert.Equal("ROM: cf-3300_basic-bios1.rom + cf-3300_disk.rom", vm.RomBadgeText);

        long version = -1;
        uint[] pixels = [];
        Assert.True(session.TryCopyPublishedFrame(ref version, ref pixels, out int width, out int height));
        Assert.Equal(MsxEmulatorSession.FrameWidth, width);
        Assert.Equal(MsxEmulatorSession.FrameHeight, height);
    }

    [Fact]
    public void MsxViewModel_PowerAndExecutionControls_TransitionStateCleanly()
    {
        MsxEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using MsxViewModel vm = new(session, settings, loc);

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
    public void MsxViewModel_CaptureDisplayOptionsAndProfilePersistence_WorkCorrectly()
    {
        MsxEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using MsxViewModel vm = new(session, settings, loc);

        IEmulatorDisplayOptions displayOptions = vm;
        Assert.Equal(MonitorPhosphorMode.Color, displayOptions.PhosphorMode);
        Assert.False(displayOptions.ShowScanlines);
        Assert.Equal(4, vm.AvailablePhosphorModes.Count);

        displayOptions.PhosphorMode = MonitorPhosphorMode.Green;
        displayOptions.ShowScanlines = true;
        Assert.Equal(MonitorPhosphorMode.Green, vm.PhosphorMode);
        Assert.True(vm.ShowScanlines);

        IEmulatorProfileSelector profileSelector = vm;
        Assert.Equal("cbios", profileSelector.SelectedProfileId);
        Assert.Equal(MsxEmulatorSession.AvailableBiosProfiles.Select(p => p.Id), profileSelector.AvailableProfileIds);
        Assert.False(profileSelector.SelectProfile("missing-profile"));
        Assert.True(profileSelector.SelectProfile("vg8020"));
        Assert.Equal("vg8020", profileSelector.SelectedProfileId);
        Assert.Equal("vg8020", session.SelectedBiosProfile.Id);
        Assert.True(settings.Current.MachineProfiles.TryGetValue("msx", out string? persistedId));
        Assert.Equal("vg8020", persistedId);

        MsxEmulatorSession restoredSession = new();
        using MsxViewModel restoredVm = new(restoredSession, settings, loc);
        Assert.Equal("vg8020", restoredVm.SelectedProfileId);
        Assert.Equal("vg8020", restoredSession.SelectedBiosProfile.Id);

        IEmulatorCaptureController capture = vm;
        Assert.False(capture.IsRecordingWav);
        Assert.False(capture.SaveScreenshotToFile(string.Empty));

        string tempDir = Path.Combine(Path.GetTempPath(), $"wpfapp4-msx-capture-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string wavPath = Path.Combine(tempDir, "capture.wav");
            Assert.True(capture.StartWavRecording(wavPath));
            Assert.True(capture.IsRecordingWav);

            if (session.HasValidRoms)
            {
                vm.StepSingleFrameForTest();
                short[] pcm = new short[735];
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
}
