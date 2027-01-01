using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Machines.Msx;
using WpfApp4.Modules.Msx.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Msx.Tests;

public sealed class MsxViewModelTests
{
    // PSG access on the MSX: register number to port $A0, value to $A1, read back from $A2.
    private static byte ReadJoystick(MsxBus bus, byte register15)
    {
        bus.Out(0xA0, 7);
        bus.Out(0xA1, 0x80); // port B output, port A input
        bus.Out(0xA0, 15);
        bus.Out(0xA1, register15);
        bus.Out(0xA0, 14);
        return bus.In(0xA2);
    }

    [Fact]
    public void PrinterExpansion_CapturesBytesAndSurvivesBiosReconfiguration()
    {
        using MsxEmulatorSession session = new();
        using MsxViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());

        Assert.Equal(["printer-fx80", "printer-fx100"], vm.CopyExpansionIds);
        Assert.True(vm.SetExpansionAttached("printer-fx80", true));
        session.PrinterForTests.WriteData(0x41);
        session.PrinterForTests.WriteStrobe(0xFE);
        Assert.Equal(1, vm.PrinterStatus?.BytesReceived);

        vm.SelectedBiosProfile = MsxEmulatorSession.AvailableBiosProfiles.Single(profile => profile.Id == "vg8010");

        Assert.Equal("fx80", vm.PrinterStatus?.ProfileId);
        Assert.Equal([0x41], vm.RawPrintout());
    }

    [Fact]
    public void Expansions_MatchCatalog()
    {
        using MsxEmulatorSession session = new();
        using MsxViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());

        Assert.Equal(MsxExpansions.All.Select(d => d.Info.Id), vm.Expansions.Select(e => e.Id));
        Assert.Equal(["printer-fx80", "printer-fx100"], vm.CopyExpansionIds);
        Assert.Equal(["printer-fx80", "printer-fx100"], MsxExpansions.All.Select(d => d.Info.Id));
    }

    [LocalRomFact]
    public void MsxBasic_LprintSendsTextAndCrLfToPrinter()
    {
        using MsxEmulatorSession session = new();
        using MsxViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        Assert.True(vm.SetExpansionAttached("printer-fx80", true));
        vm.SelectedBiosProfile = MsxEmulatorSession.AvailableBiosProfiles.Single(profile => profile.Id == "vg8020");

        string? screen = null;
        for (int i = 0; i < 300; i++)
        {
            vm.StepSingleFrameForTest();
            screen = vm.GetStatus().ScreenText;
            if (screen?.Contains("Ready", StringComparison.OrdinalIgnoreCase) == true)
            {
                break;
            }
        }

        Assert.True(vm.SendText("\r"));
        for (int i = 0; i < 20; i++) vm.StepSingleFrameForTest();
        Assert.True(vm.SendText("LPRINT \"HI\"\r"));
        for (int i = 0; i < 500 && (vm.PrinterStatus?.BytesReceived ?? 0) < 4; i++) vm.StepSingleFrameForTest();

        Assert.True(vm.RawPrintout().AsSpan().SequenceEqual(new byte[] { 0x48, 0x49, 0x0D, 0x0A }),
            $"Screen was:\n{vm.GetStatus().ScreenText}");
    }

    [Theory]
    [InlineData(0x0F, 0xEE)] // port 1, pin 8 low, pins 6/7 high: up + fire pressed
    [InlineData(0x1F, 0xFF)] // pin 8 of port 1 high: the stick has no return path
    [InlineData(0x2F, 0xEE)] // pin 8 of port 2 does not affect port 1
    [InlineData(0x0E, 0xEE)] // trigger A already pressed while pin 6 is driven low
    [InlineData(0x4F, 0xFF)] // port 2 selected, nothing held there
    public void MsxJoystick_FollowsRegister15LikeOriginalHardware(int register15, int expected)
    {
        MsxBus bus = new(new MsxMemory(new byte[32_768]), new MsxKeyboard(MsxKeyboard.ForBios(new byte[32_768])), null);
        bus.SetJoystick(1, JoystickButtons.Up | JoystickButtons.Fire);

        Assert.Equal((byte)expected, ReadJoystick(bus, (byte)register15));
    }

    [LocalRomFact]
    public void SendText_LongerThanTheKeyboardQueue_IsRefusedWhole()
    {
        MsxEmulatorSession session = new();
        using MsxViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());

        Assert.False(vm.SendText(new string('A', 300)));
        Assert.True(vm.SendText(new string('A', 256))); // nothing of the refused text was queued
    }

    [Fact]
    public void MsxJoystick_TriggerPinDrivenLow_ReadsAsPressed()
    {
        MsxBus bus = new(new MsxMemory(new byte[32_768]), new MsxKeyboard(MsxKeyboard.ForBios(new byte[32_768])), null);

        Assert.Equal(0xFF, ReadJoystick(bus, 0x0F));
        Assert.Equal(0xEF, ReadJoystick(bus, 0x0E));
    }

    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged;
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => key == "Debugger_Z80TitleFormat"
            ? $"{args[0]} · {(CurrentCulture.TwoLetterISOLanguageName == "pl" ? "monitor Z80" : "Z80 Monitor")}"
            : $"{key}:{string.Join(",", args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName)
        {
            CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            LanguageChanged?.Invoke(this, CurrentCulture);
        }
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
        Assert.Equal(WinMmPcmPlayer.WaveMapper, WinMmPcmPlayer.ResolveDeviceId(IAudioDeviceService.DefaultDeviceId));
        Assert.Equal(WinMmPcmPlayer.WaveMapper, WinMmPcmPlayer.ResolveDeviceId(null));
        Assert.Equal(2u, WinMmPcmPlayer.ResolveDeviceId("winmm:2"));
        Assert.Equal(WinMmPcmPlayer.WaveMapper, WinMmPcmPlayer.ResolveDeviceId("unknown"));

        short[] samples = [10_000, -10_000, 2_000];
        WinMmPcmPlayer.ApplyVolume(samples, volumePercent: 50, muted: false);
        Assert.Equal(5_000, samples[0]);
        Assert.Equal(-5_000, samples[1]);
        Assert.Equal(1_000, samples[2]);

        WinMmPcmPlayer.ApplyVolume(samples, volumePercent: 80, muted: true);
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

    [MsxSampleFact("MSX DOS.DSK", "vg8020-disk")]
    public void MsxViewModel_BootsMsxDosFromDisk_WhenLocalRomsAndSampleDiskPresent()
    {
        MsxEmulatorSession session = new();
        MsxBiosProfile vg8020Disk = MsxEmulatorSession.AvailableBiosProfiles.First(p => p.Id == "vg8020-disk");
        session.Reconfigure(vg8020Disk);
        string? sampleDir = SampleDirectoryLocator.Resolve("msx");
        string? dskPath = sampleDir is not null ? Path.Combine(sampleDir, "MSX DOS.DSK") : null;
        Assert.NotNull(dskPath);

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

    [MsxSampleFact("3D Tennis (1983) (Ascii) (J).rom")]
    public void MsxViewModel_Loads3DTennisCartridge_WhenLocalRomsAndSampleRomPresent()
    {
        MsxEmulatorSession session = new();
        string? sampleDir = SampleDirectoryLocator.Resolve("msx");
        string? romPath = sampleDir is not null
            ? Path.Combine(sampleDir, "3D Tennis (1983) (Ascii) (J).rom")
            : null;
        Assert.NotNull(romPath);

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
        Assert.Equal("\uE7F4", nav[0].Glyph);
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
    public void MsxControllerViewModel_MapsMultipleSlotsToPort1AndPort2Simultaneously()
    {
        MsxEmulatorSession session = new();
        StubUserSettingsService settings = new();
        settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                [MsxModule.ModuleId] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });

        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using MsxViewModel vm = new(session, settings, new StubLocalizationService(), gamepad);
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

        IEmulatorDisplayOptions displayOptions = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(vm);
        Assert.Equal(MonitorPhosphorMode.Color, displayOptions.PhosphorMode);
        Assert.False(displayOptions.ShowScanlines);
        Assert.Equal(4, vm.AvailablePhosphorModes.Count);

        displayOptions.PhosphorMode = MonitorPhosphorMode.Green;
        displayOptions.ShowScanlines = true;
        Assert.Equal(MonitorPhosphorMode.Green, vm.PhosphorMode);
        Assert.True(vm.ShowScanlines);

        IEmulatorProfileSelector profileSelector = Assert.IsAssignableFrom<IEmulatorProfileSelector>(vm);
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

        IEmulatorCaptureController capture = Assert.IsAssignableFrom<IEmulatorCaptureController>(vm);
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

    [Fact]
    public void MsxSaveState_RoundTripsCoreHardwareAndRerendersVdpImmediately()
    {
        byte[] bios = new byte[32 * 1024];
        byte[] diskRom = new byte[16 * 1024];
        MsxMemory memory = new(bios, diskRom);
        MsxKeyboard keyboard = new(MsxKeyboard.ForBios(bios));
        MsxBus bus = new(memory, keyboard);
        CpuZ80 cpu = new(bus, bus);
        bus.AttachCpu(cpu);

        // Mutate CPU, memory, VDP, AY, and bus state
        cpu.SetRegister("PC", 0x1234);
        cpu.SetRegister("AF", 0xAB42);
        cpu.SetRegister("SP", 0xF380);
        memory.PrimarySlots = 0xE4;
        memory.Write(0xFFFF, 0x5A); // SecondarySlots = 0x5A when slot 3 page 3 is selected
        memory.Ram[0xC123] = 0x7E;

        bus.Out(0x99, 0x05);
        bus.Out(0x99, 0x87); // R7 = 0x05 (backdrop color 5 = light blue)
        bus.Out(0x99, 0x00);
        bus.Out(0x99, 0x81); // R1 = 0x00 (blanked, solid backdrop)
        bus.Out(0x99, 0x34); // partial 1st address byte (SecondByte = true, AddressLatch = 0x34)
        bus.Vdp.Vram[0x1234] = 0x9B;

        bus.Out(0xA0, 0x07);
        bus.Out(0xA1, 0x38);
        bus.Out(0xA0, 0x08);
        bus.Out(0xA1, 0x0F);
        bus.Out(0xAA, 0x43); // PortC = 0x43
        bus.Advance(1001);   // _frameCycle = 1001, _nextLine = 4, _ayRemainder = 1

        MsxSaveState snapshot = new(
            MsxSaveState.CurrentVersion,
            "cbios",
            12345,
            cpu.Capture(),
            memory.CaptureState(),
            bus.Vdp.CaptureState(),
            bus.Ay.CaptureState(),
            bus.CaptureState());

        byte[] serialized = snapshot.Serialize();
        MsxSaveState restored = MsxSaveState.Deserialize(serialized);

        // Create a completely fresh machine and restore into it
        MsxMemory memory2 = new(bios, diskRom);
        MsxKeyboard keyboard2 = new(MsxKeyboard.ForBios(bios));
        MsxBus bus2 = new(memory2, keyboard2);
        CpuZ80 cpu2 = new(bus2, bus2);
        bus2.AttachCpu(cpu2);

        memory2.RestoreState(restored.Memory);
        bus2.Vdp.RestoreState(restored.Vdp);
        bus2.Ay.RestoreState(restored.Ay);
        bus2.RestoreState(restored.Bus);
        cpu2.Restore(restored.Cpu);

        Assert.Equal(0x1234, cpu2.GetRegister("PC"));
        Assert.Equal(0xAB42, cpu2.GetRegister("AF"));
        Assert.Equal(0xF380, cpu2.GetRegister("SP"));
        Assert.Equal(0xE4, memory2.PrimarySlots);
        Assert.Equal(0x5A, memory2.SecondarySlots);
        Assert.Equal(0x7E, memory2.Ram[0xC123]);
        Assert.Equal(0x05, bus2.Vdp.Registers[7]);
        Assert.Equal(0x9B, bus2.Vdp.Vram[0x1234]);
        Assert.True(restored.Vdp.SecondByte);
        Assert.Equal(0x34, restored.Vdp.AddressLatch);
        Assert.Equal(0x0F, bus2.Ay.ReadRegister(8));
        Assert.Equal(0x43, bus2.PortC);
        Assert.Equal(1001, restored.Bus.FrameCycle);
        Assert.Equal(4, restored.Bus.NextLine);
        Assert.Equal(1, restored.Bus.AyRemainder);

        // VDP frame must be immediately rendered on restore without advancing another frame
        uint[] frame = new uint[Tms9918a.FrameSize];
        long version = bus2.CopyFrameTo(frame);
        Assert.True(version > 0);
        Assert.Equal(Tms9918a.Palette[5], frame[0]);
    }

    [Fact]
    public void MsxViewModel_StateController_SupportsQuickSaveQuickLoadAndMsxStateFiles()
    {
        MsxEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using MsxViewModel vm = new(session, settings, loc);

        IEmulatorStateController stateController = Assert.IsAssignableFrom<IEmulatorStateController>(vm);
        Assert.Equal(".msxstate", stateController.StateFileExtension);
        Assert.False(stateController.HasQuickSave);
        Assert.False(stateController.QuickLoad());
        Assert.False(stateController.LoadStateFromFile(string.Empty));

        if (!session.HasValidRoms)
        {
            Assert.True(vm.PowerOff());
            Assert.False(stateController.QuickSave());
            Assert.False(stateController.SaveStateToFile("ignored.msxstate"));
            return;
        }

        for (int i = 0; i < 15; i++)
        {
            vm.StepSingleFrameForTest();
        }

        long savedCycles = session.TotalCycles;
        Assert.True(savedCycles > 0);

        Assert.True(stateController.QuickSave());
        Assert.True(stateController.HasQuickSave);
        Assert.Equal("Emulator_QuickSavedStatus", vm.StatusMessage);

        for (int i = 0; i < 20; i++)
        {
            vm.StepSingleFrameForTest();
        }

        Assert.True(session.TotalCycles > savedCycles);

        Assert.True(stateController.QuickLoad());
        Assert.Equal(savedCycles, session.TotalCycles);
        Assert.Equal("Emulator_QuickLoadedStatus", vm.StatusMessage);

        string tempDir = Path.Combine(Path.GetTempPath(), $"wpfapp4-msx-state-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string statePath = Path.Combine(tempDir, "snapshot.msxstate");
            Assert.True(stateController.SaveStateToFile(statePath));
            Assert.True(File.Exists(statePath));
            Assert.Contains("snapshot.msxstate", vm.StatusMessage, StringComparison.Ordinal);

            for (int i = 0; i < 10; i++)
            {
                vm.StepSingleFrameForTest();
            }

            Assert.True(session.TotalCycles > savedCycles);

            Assert.True(stateController.LoadStateFromFile(statePath));
            Assert.Equal(savedCycles, session.TotalCycles);
            Assert.Contains("snapshot.msxstate", vm.StatusMessage, StringComparison.Ordinal);

            string badPath = Path.Combine(tempDir, "bad.msxstate");
            File.WriteAllText(badPath, "{invalid-json");
            Assert.False(stateController.LoadStateFromFile(badPath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }

        // When powered off, state operations return false
        Assert.True(vm.PowerOff());
        Assert.False(stateController.QuickSave());
        Assert.False(stateController.QuickLoad());
        Assert.False(stateController.SaveStateToFile("ignored.msxstate"));
        Assert.False(stateController.LoadStateFromFile("ignored.msxstate"));
    }

    [Fact]
    public void MsxCassetteDeck_AndViewModel_HandleCasLoadAndTapeControl()
    {
        MsxCassetteDeck deck = new();
        Assert.False(deck.HasTape);
        Assert.False(deck.IsPlaying);
        Assert.Equal(0, deck.BlockCount);
        Assert.False(deck.Play());
        Assert.False(deck.Stop());
        Assert.False(deck.Rewind());
        Assert.False(deck.Eject());
        Assert.Throws<InvalidDataException>(() => deck.Load("empty.cas", []));
        Assert.Throws<InvalidDataException>(() => deck.Load("nosync.cas", [0x00, 0x01, 0x02]));

        byte[] header = [0x1F, 0xA6, 0xDE, 0xBA, 0xCC, 0x13, 0x7D, 0x74];
        byte[] block1 = [0xD0, 0xD0, 0xD0, 0x41, 0x42];
        byte[] block2 = [0x01, 0x02, 0x03, 0x04];
        byte[] casBytes = [.. header, .. block1, .. header, .. block2];

        deck.Load("game.cas", casBytes);
        Assert.True(deck.HasTape);
        Assert.False(deck.IsPlaying);
        Assert.Equal("game.cas", deck.TapeName);
        Assert.Equal(2, deck.BlockCount);
        Assert.Equal(block1, deck.GetBlock(0).ToArray());
        Assert.Equal(block2, deck.GetBlock(1).ToArray());

        string tempDir = Path.Combine(Path.GetTempPath(), $"wpfapp4-msx-cas-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string casPath = Path.Combine(tempDir, "test-tape.cas");
            File.WriteAllBytes(casPath, casBytes);

            MsxEmulatorSession session = new();
            StubUserSettingsService settings = new();
            StubLocalizationService loc = new();
            using MsxViewModel vm = new(session, settings, loc);

            Assert.True(vm.LoadTape(casPath));
            Assert.True(vm.HasTapeLoaded);
            Assert.False(vm.IsTapePlaying);
            Assert.Equal(casPath, vm.LoadedTapePath);
            Assert.Equal(2, session.TapeBlockCount);

            EmulatorRuntimeStatus status = vm.GetStatus();
            Assert.Equal(casPath, status.MountedTapePath);
            Assert.Equal("Stopped", status.TapeState);

            Assert.True(vm.TapeControl("play"));
            Assert.True(vm.IsTapePlaying);
            Assert.Equal("Playing", vm.GetStatus().TapeState);

            Assert.True(vm.TapeControl("stop"));
            Assert.False(vm.IsTapePlaying);
            Assert.Equal("Stopped", vm.GetStatus().TapeState);

            Assert.True(vm.TapeControl("play"));
            Assert.True(vm.TapeControl("rewind"));
            Assert.False(vm.IsTapePlaying);
            Assert.Equal("Stopped", vm.GetStatus().TapeState);

            Assert.False(vm.TapeControl("unknown-action"));

            Assert.True(vm.TapeControl("eject"));
            Assert.False(vm.HasTapeLoaded);
            Assert.False(vm.IsTapePlaying);
            Assert.Null(vm.LoadedTapePath);
            Assert.Null(vm.GetStatus().MountedTapePath);
            Assert.Equal("Empty", vm.GetStatus().TapeState);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MsxViewModel_DebuggerController_ExposesZ80RegistersDisassemblyMemoryAndBreakpoints()
    {
        MsxEmulatorSession session = new();
        Assert.Empty(session.ReadRegisters());

        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using MsxViewModel vm = new(session, settings, loc);

        IEmulatorDebuggerController debugger = Assert.IsAssignableFrom<IEmulatorDebuggerController>(vm);
        Assert.Equal("Zilog Z80", debugger.CpuArchitecture);
        Assert.Equal("MSX1 · Z80 Monitor", vm.Debugger.Title);
        loc.SetLanguage("pl-PL");
        Assert.Equal("MSX1 · monitor Z80", vm.Debugger.Title);
        loc.SetLanguage("en-US");
        Assert.Equal("MSX1 · Z80 Monitor", vm.Debugger.Title);
        Assert.Equal("C000", vm.Debugger.MemoryAddressHex);
        Assert.False(debugger.IsDebuggerOpen);
        Assert.False(vm.ShowDebugger);

        // Breakpoint management works regardless of ROM availability and stays sorted
        Assert.True(debugger.ToggleBreakpoint(0x4010));
        Assert.True(debugger.ToggleBreakpoint(0x0008));
        Assert.Equal([0x0008, 0x4010], debugger.GetBreakpoints());
        Assert.False(debugger.ToggleBreakpoint(0x4010));
        Assert.Equal([0x0008], debugger.GetBreakpoints());

        debugger.IsDebuggerOpen = true;
        Assert.True(vm.ShowDebugger);

        debugger.ClearBreakpoints();
        Assert.Empty(debugger.GetBreakpoints());

        if (!session.HasValidRoms)
        {
            return;
        }

        // The monitor fills its breakpoint summary on a refresh, which needs the machine built.
        Assert.Equal("—", vm.Debugger.BreakpointsSummary);
        Assert.True(debugger.ToggleBreakpoint(0x0008));
        Assert.Equal("$0008", vm.Debugger.BreakpointsSummary);
        debugger.ClearBreakpoints();

        IReadOnlyList<CpuRegisterSnapshot> regs = debugger.ReadRegisters();
        Assert.Equal(17, regs.Count);
        Assert.Contains(regs, r => r.Name == "PC" && r.BitWidth == 16);
        Assert.Contains(regs, r => r.Name == "AF" && r.BitWidth == 16);
        Assert.Contains(regs, r => r.Name == "AF'" && r.BitWidth == 16);
        Assert.Contains(regs, r => r.Name == "IX" && r.BitWidth == 16);
        Assert.Contains(regs, r => r.Name == "IY" && r.BitWidth == 16);
        Assert.Contains(regs, r => r.Name == "IFF1" && r.BitWidth == 1);
        Assert.Contains(regs, r => r.Name == "IM" && r.BitWidth == 2);

        byte[] mem = debugger.ReadMemory(0x0000, 32);
        Assert.Equal(32, mem.Length);

        string disasm = debugger.DisassembleAt(0x0000, 6);
        Assert.False(string.IsNullOrWhiteSpace(disasm));

        long cyclesBefore = session.TotalCycles;
        debugger.StepInstruction();
        Assert.True(session.TotalCycles > cyclesBefore);
        Assert.False(session.BreakpointHit);

        ushort secondPc = (ushort)debugger.ReadRegisters().First(r => r.Name == "PC").Value;
        Assert.NotEqual(0x0000, secondPc);

        vm.Debugger.Refresh();
        RegisterCellViewModel pcCell = vm.Debugger.Groups.SelectMany(static g => g.Cells).Single(static c => c.Name == "PC");
        Assert.Equal($"${secondPc:X4}", pcCell.Text);
        Assert.False(string.IsNullOrWhiteSpace(vm.Debugger.DisassemblyText));
        Assert.Contains("$C000:", vm.Debugger.MemoryHexDump, StringComparison.Ordinal);

        // Verify StepAndPublishFrame stops immediately when hitting a breakpoint
        session.Reset();
        Assert.True(debugger.ToggleBreakpoint(secondPc));
        bool hit = session.StepAndPublishFrame();
        Assert.True(hit);
        Assert.True(session.BreakpointHit);
        Assert.Equal(secondPc, (ushort)debugger.ReadRegisters().First(r => r.Name == "PC").Value);

        debugger.ClearBreakpoints();
        Assert.False(session.BreakpointHit);
    }
}
