using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Machines.Cpc;
using WpfApp4.Emu.Runtime.Profiles;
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
        public Task<bool> TryExecuteAsync(string id) => Task.FromResult(false);
        public IReadOnlyList<CommandPaletteItem> Search(string? query) => Items;
    }

    private sealed class FakeGamepadInputService : IGamepadInputService
    {
        public GamepadState NextState { get; set; } = new(false, 0, GamepadButtons.None, 0, 0, 0, 0, 0, 0);

        public Dictionary<int, GamepadState> StatesBySlot { get; } = [];

        public GamepadState GetState(int slotIndex, double deadzone = 0.12) =>
            StatesBySlot.TryGetValue(slotIndex, out GamepadState state) ? state : NextState;

        public IReadOnlyList<int> GetConnectedSlots() => NextState.IsConnected ? [NextState.SlotIndex] : [];

        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => true;
    }

    [LocalRomFact]
    public void SendText_LongerThanTheKeyboardQueue_IsRefusedWhole()
    {
        CpcEmulatorSession session = new();
        using AmstradViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());

        Assert.False(vm.SendText(new string('A', 300)));
        Assert.True(vm.SendText(new string('A', 256))); // nothing of the refused text was queued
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
    public void PrinterExpansion_CapturesBytesAndSurvivesModelReconfiguration()
    {
        using CpcEmulatorSession session = new();
        using AmstradViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());

        Assert.Equal(["printer-fx80", "printer-fx100"], vm.CopyExpansionIds);
        Assert.True(vm.SetExpansionAttached("printer-fx80", true));
        session.PrinterForTests.Write(0x41);
        session.PrinterForTests.Write(0xC1);
        Assert.Equal(1, vm.PrinterStatus?.BytesReceived);

        vm.SelectedModel = CpcModel.Cpc464;

        Assert.Equal("fx80", vm.PrinterStatus?.ProfileId);
        Assert.Equal([0x41], vm.RawPrintout());
    }

    [LocalRomFact]
    public void AmstradBasic_DisplayModeFollowsTheGateArray()
    {
        using CpcEmulatorSession session = new();
        using AmstradViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        for (int i = 0; i < 100; i++) vm.StepSingleFrameForTest();
        Assert.True(vm.SendText("MODE 0\r"));
        for (int i = 0; i < 60; i++) vm.StepSingleFrameForTest();
        Assert.Equal("20x25", ((IEmulatorDisplayOptions)vm).DisplayMode);
        Assert.True(vm.SendText("MODE 2\r"));
        for (int i = 0; i < 60; i++) vm.StepSingleFrameForTest();
        Assert.Equal("80x25", ((IEmulatorDisplayOptions)vm).DisplayMode);
    }

    [LocalRomFact]
    public void DriveBWriteEnableChangesOnlyTheInsertedDisk()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cpc-write-{Guid.NewGuid():N}.dsk");
        byte[] image = new byte[256];
        System.Text.Encoding.ASCII.GetBytes("EXTENDED CPC DSK").CopyTo(image, 0);
        image[0x30] = 1;
        image[0x31] = 1;
        File.WriteAllBytes(path, image);
        try
        {
            using CpcEmulatorSession session = new();
            using AmstradViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
            Assert.False(vm.SetExpansionAttached("drive-b-write", true));
            Assert.True(vm.InsertDisk(path, 1));
            Assert.True(vm.SetExpansionAttached("drive-b-write", true));
            Assert.True(session.ReadDisk(1).Writable);
            Assert.False(session.ReadDisk(0).Writable);
            using CpcEmulatorSession other = new();
            Assert.False(other.InsertDisk(path, 1));
            Assert.True(vm.SetExpansionAttached("drive-b-write", false));
            Assert.False(session.ReadDisk(1).Writable);
            Assert.True(other.InsertDisk(path, 1));
            Assert.False(vm.SetExpansionAttached("drive-b-write", true));
        }
        finally { File.Delete(path); }
    }

    [LocalRomFact]
    public void AmstradBasic_BulkTextIsAcceptedCompletely()
    {
        using CpcEmulatorSession session = new();
        using AmstradViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        for (int i = 0; i < 100; i++) vm.StepSingleFrameForTest();
        Assert.Contains("Ready", vm.GetStatus().ScreenText, StringComparison.OrdinalIgnoreCase);
        Assert.True(vm.SendText("10 PRINT \"HELLO WORLD\"\r20 PRINT 6*7\rRUN\r"));
        for (int i = 0; i < 400; i++) vm.StepSingleFrameForTest();
        Assert.Contains("HELLO WORLD", vm.GetStatus().ScreenText, StringComparison.Ordinal);
        Assert.Contains("42", vm.GetStatus().ScreenText, StringComparison.Ordinal);
    }

    [LocalRomFact]
    public void AmstradBasic_PrintHashEightSendsTextAndLineEndingToPrinter()
    {
        using CpcEmulatorSession session = new();
        using AmstradViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        Assert.True(vm.SetExpansionAttached("printer-fx80", true));

        string? screen = null;
        for (int i = 0; i < 100; i++)
        {
            vm.StepSingleFrameForTest();
            screen = vm.GetStatus().ScreenText;
            if (screen?.Contains("Ready", StringComparison.OrdinalIgnoreCase) == true)
            {
                break;
            }
        }

        Assert.Contains("Ready", screen, StringComparison.OrdinalIgnoreCase);
        Assert.True(vm.SendText("\r"));
        for (int i = 0; i < 20; i++)
        {
            vm.StepSingleFrameForTest();
        }
        Assert.True(vm.SendText("PRINT #8,\"HI\"\r"));
        for (int i = 0; i < 300 && (vm.PrinterStatus?.BytesReceived ?? 0) < 4; i++)
        {
            vm.StepSingleFrameForTest();
        }

        Assert.True(vm.RawPrintout().AsSpan().SequenceEqual(new byte[] { 0x48, 0x49, 0x0D, 0x0A }),
            $"Screen was:\n{vm.GetStatus().ScreenText}");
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
        Assert.Equal(WinMmPcmPlayer.WaveMapper, WinMmPcmPlayer.ResolveDeviceId(IAudioDeviceService.DefaultDeviceId));
        Assert.Equal(WinMmPcmPlayer.WaveMapper, WinMmPcmPlayer.ResolveDeviceId(null));
        Assert.Equal(3u, WinMmPcmPlayer.ResolveDeviceId("winmm:3"));
        Assert.Equal(WinMmPcmPlayer.WaveMapper, WinMmPcmPlayer.ResolveDeviceId("unknown"));

        short[] samples = [10_000, -10_000, 2_000];
        WinMmPcmPlayer.ApplyVolume(samples, volumePercent: 50, muted: false);
        Assert.Equal(5_000, samples[0]);
        Assert.Equal(-5_000, samples[1]);
        Assert.Equal(1_000, samples[2]);

        WinMmPcmPlayer.ApplyVolume(samples, volumePercent: 80, muted: true);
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

    [CpmDiskFact]
    public void AmstradViewModel_BootsCpmOn6128Sp1Disk_WhenLocalRomsAndSampleDiskPresent()
    {
        CpcEmulatorSession session = new();
        string? sampleDir = SampleDirectoryLocator.Resolve("amstrad");
        string? dskPath = sampleDir is not null ? Path.Combine(sampleDir, "6128SP_1.DSK") : null;
        Assert.NotNull(dskPath);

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
        // Timed PIO transfers take additional emulated frames during CP/M boot.
        for (int i = 0; i < 600; i++)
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
        Assert.Equal("\uE7F4", nav[0].Glyph);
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
    public void CpcModel_Cpc664_IsCorrectlyConfiguredAndContainedInViewModel()
    {
        CpcModel? model = CpcModel.For("cpc664");
        Assert.NotNull(model);
        Assert.Equal(64, model.RamKb);
        Assert.True(model.HasFloppy);
        Assert.Equal("cpc664", model.Key);

        CpcEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using AmstradViewModel vm = new(session, settings, loc);

        Assert.Contains(CpcModel.Cpc664, vm.AvailableModels);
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
        Assert.Equal((byte)(0xFF ^ 0x11), keyboard.ReadRow(9));
        Assert.Equal((byte)0xFF, keyboard.ReadRow(6));

        bus.SetJoystick(2, JoystickButtons.Down | JoystickButtons.Right | JoystickButtons.Fire);
        Assert.Equal(JoystickButtons.Down | JoystickButtons.Right | JoystickButtons.Fire, bus.GetJoystick(2));
        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, bus.GetJoystick(1));
        Assert.Equal((byte)(0xFF ^ 0x1A), keyboard.ReadRow(6));
        Assert.Equal((byte)(0xFF ^ 0x11), keyboard.ReadRow(9));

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
    public void AmstradControllerViewModel_MapsMultipleSlotsToPort1AndPort2Simultaneously()
    {
        CpcEmulatorSession session = new();
        StubUserSettingsService settings = new();
        settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["amstrad"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });

        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using AmstradViewModel vm = new(session, settings, new StubLocalizationService(), gamepad);
        bool initialized = session.EnsureInitialized();
        vm.Controller.PollAndApply();

        Assert.True(vm.Controller.IsGamepadConnected);
        Assert.True(vm.Controller.UpActive);
        Assert.True(vm.Controller.FireActive);
        if (initialized)
        {
            Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystick(1));
            Assert.Equal(JoystickButtons.Right, session.GetJoystick(2));
        }

        // Switching the inspector dropdown must keep Port 1 driven when explicitly assigned.
        vm.Controller.SelectedPort = 2;
        vm.Controller.PollAndApply();
        Assert.True(vm.Controller.RightActive);
        Assert.False(vm.Controller.FireActive);
        if (initialized)
        {
            Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystick(1));
            Assert.Equal(JoystickButtons.Right, session.GetJoystick(2));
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

        IEmulatorCaptureController capture = Assert.IsAssignableFrom<IEmulatorCaptureController>(vm);
        IEmulatorDisplayOptions display = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(vm);
        IEmulatorProfileSelector profiles = Assert.IsAssignableFrom<IEmulatorProfileSelector>(vm);

        // IEmulatorProfileSelector + persistence to UserSettings.MachineProfiles["amstrad"]
        Assert.Equal("cpc6128", profiles.SelectedProfileId);
        Assert.Equal(["cpc6128", "cpc664", "cpc464"], profiles.AvailableProfileIds);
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

    [Fact]
    public void CpcSaveState_SerializeDeserializeAndRestore_PreservesFullMachineState()
    {
        byte[] rom32k = new byte[0x8000];
        // Z80 program at 0x0000: LD A,0x5A; LD (0x4000),A; LD BC,0x1234; HALT
        rom32k[0] = 0x3E; rom32k[1] = 0x5A;
        rom32k[2] = 0x32; rom32k[3] = 0x00; rom32k[4] = 0x40;
        rom32k[5] = 0x01; rom32k[6] = 0x34; rom32k[7] = 0x12;
        rom32k[8] = 0x76;

        byte[] amsdos = new byte[0x4000];
        amsdos[0] = 0xAA;

        BuiltMachine built = CpcMachine.Create(CpcModel.Cpc6128, rom32k, amsdos);
        CpcBus bus = Assert.IsType<CpcBus>(built.Devices["bus"]);

        // Execute the ROM snippet so CPU registers, cycles, and RAM are non-trivial
        _ = built.Machine.Run(40, CancellationToken.None);
        Assert.Equal((byte)0x5A, bus.Memory.Ram[0x4000]);

        // Mutate Memory banking & ROM flags (config 1 maps bank 7 into slot 3 -> offset 0x1C000)
        bus.Memory.SetRamConfiguration(1);
        bus.Memory.Write(0xC123, 0x7E);
        bus.Memory.LowerRomEnabled = false;
        bus.Memory.UpperRomEnabled = true;
        bus.Memory.UpperRom = 7;

        // Mutate Gate Array
        bus.GateArray.Write(0x10); // Select border pen (16)
        bus.GateArray.Write(0x54); // Border color 0x14
        bus.GateArray.Write(0x02); // Select pen 2
        bus.GateArray.Write(0x4B); // Pen 2 color 0x0B
        bus.GateArray.Write(0x82); // Requested mode 2 (keep ROM flags via memory above? Note: 0x82 enables lower+upper ROM!)
        bus.Memory.LowerRomEnabled = false;
        bus.Memory.UpperRom = 7;

        // Mutate CRTC
        bus.Crtc.Write(0, 12);
        bus.Crtc.Write(1, 0x28);
        bus.Crtc.Write(0, 13);
        bus.Crtc.Write(1, 0x10);
        bus.Crtc.Write(0, 6);

        // Mutate AY & PPI
        bus.Ay.Out(0, 7);
        bus.Ay.Out(1, 0x38);
        bus.Ay.Out(0, 8);
        bus.Ay.Out(1, 0x0F);
        bus.Ppi.Write(0, 0x33);
        bus.Ppi.Write(2, 0x15); // motor on + row 5
        bus.Ppi.Write(3, 0x09); // bit 4 = 1 (control word tracked)

        // Advance bus by non-multiple-of-4 cycles to produce non-zero _cycleRemainder
        bus.Advance(7);

        CpcSaveState captured = CpcSaveState.Capture(CpcModel.Cpc6128, built.Machine.Cpu, bus, 98765);
        byte[] jsonBytes = captured.Serialize();
        CpcSaveState restored = CpcSaveState.Deserialize(jsonBytes);

        Assert.Equal(CpcSaveState.CurrentVersion, restored.Version);
        Assert.Equal(CpcModel.Cpc6128.Key, restored.ModelId);
        Assert.Equal(98765, restored.TotalCycles);
        Assert.Equal(captured.Cpu.State, restored.Cpu.State);
        Assert.Equal(captured.Bus.CycleRemainder, restored.Bus.CycleRemainder);
        Assert.Equal(captured.Ppi.ControlWord, restored.Ppi.ControlWord);
        Assert.Equal(captured.Crtc.SelectedRegister, restored.Crtc.SelectedRegister);

        // Reset machine completely so every register & byte diverges
        built.Machine.Reset();
        Assert.Equal((byte)0x00, bus.Memory.Ram[0x4000]);
        Assert.Equal((byte)0x00, bus.Memory.Ram[0x1C123]);
        Assert.True(bus.Memory.LowerRomEnabled);
        Assert.Equal(0, bus.Memory.RamConfiguration);

        // Restore into the machine and verify all subsystems
        restored.RestoreTo(built.Machine.Cpu, bus);

        Assert.Equal((byte)0x5A, bus.Memory.Ram[0x4000]);
        Assert.Equal((byte)0x7E, bus.Memory.Ram[0x1C123]);
        Assert.False(bus.Memory.LowerRomEnabled);
        Assert.True(bus.Memory.UpperRomEnabled);
        Assert.Equal((byte)7, bus.Memory.UpperRom);
        Assert.Equal(1, bus.Memory.RamConfiguration);

        Assert.Equal((byte)0x14, bus.GateArray.Ink(16));
        Assert.Equal((byte)0x0B, bus.GateArray.Ink(2));
        Assert.Equal(captured.GateArray.SelectedPen, bus.GateArray.CaptureState().SelectedPen);
        Assert.Equal(captured.GateArray.RequestedMode, bus.GateArray.CaptureState().RequestedMode);

        Crtc6545State crtcAfter = bus.Crtc.CaptureState();
        Assert.Equal((byte)6, crtcAfter.SelectedRegister);
        Assert.Equal((byte)0x28, crtcAfter.Registers[12]);
        Assert.Equal((byte)0x10, crtcAfter.Registers[13]);
        Assert.Equal(captured.Crtc.Column, crtcAfter.Column);
        Assert.Equal(captured.Crtc.Row, crtcAfter.Row);
        Assert.Equal(captured.Crtc.Raster, crtcAfter.Raster);

        CpcPpiState ppiAfter = bus.Ppi.CaptureState();
        Assert.Equal(captured.Ppi.PortA, ppiAfter.PortA);
        Assert.Equal(captured.Ppi.PortC, ppiAfter.PortC);
        Assert.Equal(captured.Ppi.ControlWord, ppiAfter.ControlWord);
        Assert.Equal(captured.Ppi.MotorOn, ppiAfter.MotorOn);

        Assert.Equal((byte)0x38, bus.Ay.ReadRegister(7));
        Assert.Equal((byte)0x0F, bus.Ay.ReadRegister(8));
        Assert.Equal(captured.Bus, bus.CaptureState());

        CpuSnapshot cpuAfter = built.Machine.Cpu.Capture();
        Assert.Equal(captured.Cpu.State, cpuAfter.State);

        // Verify Deserialize rejects invalid version and unknown model
        CpcSaveState badVersion = restored with { Version = 99 };
        _ = Assert.Throws<InvalidDataException>(() => CpcSaveState.Deserialize(badVersion.Serialize()));
        CpcSaveState badModel = restored with { ModelId = "cpc9999" };
        _ = Assert.Throws<InvalidDataException>(() => CpcSaveState.Deserialize(badModel.Serialize()));
    }

    [Fact]
    public void AmstradViewModel_StateController_QuickSaveQuickLoadAndFileRoundTripWork()
    {
        CpcEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using AmstradViewModel vm = new(session, settings, loc);

        IEmulatorStateController stateController = Assert.IsAssignableFrom<IEmulatorStateController>(vm);
        Assert.Equal(".cpcstate", stateController.StateFileExtension);
        Assert.False(stateController.HasQuickSave);
        Assert.False(vm.QuickLoadCommand.CanExecute(null));
        Assert.False(stateController.QuickLoad());

        if (!session.HasValidRoms)
        {
            Assert.False(stateController.QuickSave());
            return;
        }

        // Boot CPC 6128 to Ready prompt and capture snapshot
        for (int i = 0; i < 60; i++)
        {
            vm.StepSingleFrameForTest();
        }

        CpcSaveState baseline = session.CaptureSaveState();
        Assert.True(baseline.TotalCycles > 0);

        // QuickSave (F5)
        vm.QuickSaveCommand.Execute(null);
        Assert.True(stateController.HasQuickSave);
        Assert.True(vm.QuickLoadCommand.CanExecute(null));
        Assert.Equal("Emulator_QuickSavedStatus", vm.StatusMessage);

        // Advance machine further so cycles, CPU PC, and RAM diverge from baseline
        vm.SendText("PRINT 12345\r");
        for (int i = 0; i < 20; i++)
        {
            vm.StepSingleFrameForTest();
        }

        Assert.True(session.TotalCycles > baseline.TotalCycles);
        CpcSaveState diverged = session.CaptureSaveState();
        Assert.False(baseline.Memory.Ram.AsSpan().SequenceEqual(diverged.Memory.Ram));

        // QuickLoad (F9) restores baseline CPU & RAM & TotalCycles
        vm.QuickLoadCommand.Execute(null);
        Assert.Equal(baseline.TotalCycles, session.TotalCycles);
        Assert.Equal("Emulator_QuickLoadedStatus", vm.StatusMessage);
        CpcSaveState afterQuickLoad = session.CaptureSaveState();
        Assert.Equal(baseline.Cpu.State, afterQuickLoad.Cpu.State);
        Assert.True(baseline.Memory.Ram.AsSpan().SequenceEqual(afterQuickLoad.Memory.Ram));

        // SaveStateToFile / LoadStateFromFile (.cpcstate) round-trip
        string tempDir = Path.Combine(Path.GetTempPath(), $"WpfApp4CpcState_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string statePath = Path.Combine(tempDir, "test.cpcstate");
            Assert.True(stateController.SaveStateToFile(statePath));
            Assert.True(File.Exists(statePath));
            Assert.StartsWith("Emulator_StateSavedFormat:", vm.StatusMessage, StringComparison.Ordinal);

            // Reset machine so CPU/RAM/cycles return to cold boot state
            session.Reset();
            Assert.Equal(0, session.TotalCycles);

            // Load .cpcstate back and verify CPU & RAM restoration
            Assert.True(stateController.LoadStateFromFile(statePath));
            Assert.Equal(baseline.TotalCycles, session.TotalCycles);
            Assert.StartsWith("Emulator_StateLoadedFormat:", vm.StatusMessage, StringComparison.Ordinal);

            CpcSaveState afterFileLoad = session.CaptureSaveState();
            Assert.Equal(baseline.Cpu.State, afterFileLoad.Cpu.State);
            Assert.True(baseline.Memory.Ram.AsSpan().SequenceEqual(afterFileLoad.Memory.Ram));

            // Invalid / missing file returns false gracefully
            Assert.False(stateController.LoadStateFromFile(Path.Combine(tempDir, "missing.cpcstate")));
            string corruptPath = Path.Combine(tempDir, "corrupt.cpcstate");
            File.WriteAllText(corruptPath, "{not-valid-json");
            Assert.False(stateController.LoadStateFromFile(corruptPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void AmstradViewModel_Z80DebuggerController_InspectsStepsAndTracksBreakpoints()
    {
        CpcEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using AmstradViewModel vm = new(session, settings, loc);

        IEmulatorDebuggerController dbg = Assert.IsAssignableFrom<IEmulatorDebuggerController>(vm);
        Assert.Equal("Zilog Z80", dbg.CpuArchitecture);
        Assert.False(dbg.IsDebuggerOpen);
        Assert.False(vm.ShowDebugger);
        Assert.Equal("Debugger_Z80TitleFormat:Amstrad CPC", vm.Debugger.Title);
        Assert.Equal("C000", vm.Debugger.MemoryAddressHex);

        // Breakpoint add / sort / toggle-off / clear work independently of ROM availability
        Assert.True(dbg.ToggleBreakpoint(0x1_0040)); // 16-bit hardware aliases this to $0040
        Assert.True(dbg.ToggleBreakpoint(0x0010));
        Assert.Equal([(uint)0x0010, (uint)0x0040], dbg.GetBreakpoints());
        Assert.False(dbg.ToggleBreakpoint(0x0010));
        Assert.Equal([(uint)0x0040], dbg.GetBreakpoints());
        dbg.ClearBreakpoints();
        Assert.Empty(dbg.GetBreakpoints());

        if (!session.HasValidRoms)
        {
            Assert.Empty(dbg.ReadRegisters());
            return;
        }

        vm.StepSingleFrameForTest();

        IReadOnlyList<CpuRegisterSnapshot> regs = dbg.ReadRegisters();
        Assert.NotEmpty(regs);
        Assert.Contains(regs, r => r.Name == "PC" && r.BitWidth == 16);
        Assert.Contains(regs, r => r.Name == "SP" && r.BitWidth == 16);
        Assert.Contains(regs, r => r.Name == "AF" && r.BitWidth == 16);
        Assert.Contains(regs, r => r.Name == "IFF1" && r.BitWidth == 1);
        Assert.Contains(regs, r => r.Name == "IM" && r.BitWidth == 2);

        byte[] mem = dbg.ReadMemory(0x0000, 16);
        Assert.Equal(16, mem.Length);

        string disasm = dbg.DisassembleAt(0x0000, 5);
        string[] lines = disasm.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lines.Length);
        Assert.StartsWith("$0000:", lines[0], StringComparison.Ordinal);

        long cyclesBefore = session.TotalCycles;
        dbg.StepInstruction();
        Assert.True(session.TotalCycles > cyclesBefore);

        // Opening debugger and refreshing populates registers, disassembly, and C000 RAM hex dump
        dbg.IsDebuggerOpen = true;
        Assert.True(vm.ShowDebugger);
        vm.Debugger.Refresh();
        IReadOnlyList<CpuRegisterSnapshot> shown = dbg.ReadRegisters();
        CpuRegisterSnapshot shownPc = shown.Single(static r => r.Name == "PC");
        CpuRegisterSnapshot shownAfAlt = shown.Single(static r => r.Name == "AF'");
        List<RegisterCellViewModel> cells = [.. vm.Debugger.Groups.SelectMany(static g => g.Cells)];
        Assert.Equal($"${shownPc.Value:X4}", cells.Single(static c => c.Name == "PC").Text);
        Assert.Equal($"${shownAfAlt.Value:X4}", cells.Single(static c => c.Name == "AF'").Text);
        Assert.False(string.IsNullOrWhiteSpace(vm.Debugger.DisassemblyText));
        Assert.Contains("$C000:", vm.Debugger.MemoryHexDump, StringComparison.Ordinal);

        // Breakpoint hit stops StepAndPublishFrame() at the target PC and Resume steps past it
        session.Reset();
        dbg.StepInstruction();
        ushort bpAddress = (ushort)dbg.ReadRegisters().Single(static r => r.Name == "PC").Value;
        session.Reset();

        Assert.True(dbg.ToggleBreakpoint(bpAddress));
        bool hit = session.StepAndPublishFrame();
        Assert.True(hit);
        Assert.True(session.BreakpointHit);
        Assert.Equal(bpAddress, (ushort)dbg.ReadRegisters().Single(static r => r.Name == "PC").Value);

        long cyclesAtBp = session.TotalCycles;
        dbg.ClearBreakpoints();
        Assert.False(session.StepAndPublishFrame());
        Assert.False(session.BreakpointHit);
        Assert.True(session.TotalCycles > cyclesAtBp);
    }
}
