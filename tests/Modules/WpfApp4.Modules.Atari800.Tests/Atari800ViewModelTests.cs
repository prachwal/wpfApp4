using WpfApp4.Emu.Abstractions.Configuration.Machines;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Atari800;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Modules.Atari800.Behaviors;
using WpfApp4.Modules.Atari800.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Atari800.Tests;

public sealed class Atari800ViewModelTests
{
    [Fact]
    public void ConfigurationReportsOsAndBasicOnlyForXlProfiles()
    {
        using Atari800EmulatorSession session = new();
        using Atari800ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        var xl = Assert.Single(vm.RomSets.Status(Atari800Profile.Atari800XlPal.Id));
        var original = Assert.Single(vm.RomSets.Status(Atari800Profile.Atari800OsB.Id));
        Assert.Equal(2, xl.Spec.Files.Count);
        Assert.Contains(xl.Spec.Files, file => file.Role == "basic" && file.Paths.Contains("atari800/ATARIBAS.ROM"));
        Assert.Equal("os", Assert.Single(original.Spec.Files).Role);
        Assert.Equal(xl.Missing.Count == 0, xl.IsAvailable);
        Assert.Equal(original.Missing.Count == 0, original.IsAvailable);
    }

    [Fact]
    public void ConfigurationAppliesProfileMetadataOnResetAndRefusesUnsupportedRam()
    {
        using Atari800EmulatorSession session = new();
        using Atari800ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        var target = vm.Catalog.Presets.Single(p => p.Id == Atari800Profile.Atari130XePal.Id);
        Assert.True(vm.SetConfiguration(target));
        Assert.True(vm.Reset());
        Assert.Equal(target.Id, session.SelectedProfile.Id);
        Assert.Equal(128, vm.ActiveConfiguration?.NumberParameter(MachineConfiguration.RamParameter));
        Assert.Equal<long?>(Atari800Profile.Atari130XePal.ClockHz, vm.ActiveConfiguration?.NumberParameter(MachineConfiguration.ClockParameter));

        Assert.True(vm.SetConfiguration(target.WithNumberParameter(MachineConfiguration.RamParameter, 256)));
        Assert.False(vm.Reset());
        Assert.NotNull(vm.ConfigurationRefusal);
        Assert.Equal(target.Id, session.SelectedProfile.Id);
    }

    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged;
        public string GetString(string key) => key == "Atari800_SystemResetStatus"
            ? CurrentCulture.TwoLetterISOLanguageName == "pl" ? "Reset systemu" : "System reset"
            : key;
        public string Format(string key, params object[] args) => key == "Debugger_6502TitleFormat"
            ? CurrentCulture.TwoLetterISOLanguageName == "pl"
                ? $"{args[0]} · monitor MOS 6502"
                : $"{args[0]} · MOS 6502 Monitor"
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
    public void Atari800Module_RegistersServicesNavigationAndCommands()
    {
        Atari800Module module = new();
        Assert.Equal("atari800", module.Id);
        Assert.Equal("Atari 800 / 800XL", module.Name);
        Assert.Equal(62, module.Order);

        IReadOnlyList<ModuleNavigationDescriptor> nav = module.GetNavigationItems();
        Assert.Single(nav);
        Assert.Equal("atari800", nav[0].Id);
        Assert.Equal("Nav_Atari800", nav[0].LabelKey);
        Assert.Equal("\uE7F4", nav[0].Glyph);
        Assert.Equal(typeof(Atari800ViewModel), nav[0].ViewModelType);
        Assert.Equal(62, nav[0].Order);

        IReadOnlyList<Uri> resources = module.GetResourceDictionaryUris();
        Assert.Single(resources);
        Assert.Equal(
            "pack://application:,,,/WpfApp4.Modules.Atari800;component/Resources/Atari800Templates.xaml",
            resources[0].OriginalString);

        ServiceCollection services = new();
        IConfiguration config = new ConfigurationBuilder().Build();
        services.AddSingleton<IUserSettingsService, StubUserSettingsService>();
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        services.AddSingleton<INavigationService, StubNavigationService>();
        module.RegisterServices(services, config);

        using ServiceProvider sp = services.BuildServiceProvider();
        Atari800ViewModel vm = sp.GetRequiredService<Atari800ViewModel>();
        IEmulatorRuntimeController controller = sp.GetRequiredService<IEmulatorRuntimeController>();
        Assert.Same(vm, controller);

        StubCommandRegistry commands = new();
        module.RegisterCommands(commands, sp);
        Assert.Single(commands.Items);
        Assert.Equal("nav.atari800", commands.Items[0].Id);
    }

    /// <summary>The emulation thread keeps the session lock while it waits for FujiNet; a UI tick must not wait with it.</summary>
    [Fact]
    public async Task PresentTick_DoesNotFreezeWhileTheSessionIsBusy()
    {
        using Atari800EmulatorSession session = new();
        FakeGamepadInputService gamepad = new() { NextState = new(true, 0, GamepadButtons.None, 0, 0, 0, 0, 0, 0) };
        using Atari800ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService(), gamepad);
        session.SetFujiNet(true, 0);
        vm.IsRunning = true;
        var tick = typeof(Atari800ViewModel).GetMethod("OnPresentTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Lock gate = (Lock)typeof(Atari800EmulatorSession)
            .GetField("_sync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(session)!;
        using ManualResetEventSlim held = new();
        using ManualResetEventSlim release = new();
        Thread holder = new(() => { lock (gate) { held.Set(); release.Wait(TimeSpan.FromSeconds(10)); } });
        holder.Start();
        Assert.True(held.Wait(TimeSpan.FromSeconds(5)));
        try
        {
            Task ticked = Task.Run(() => tick.Invoke(vm, null));
            await ticked.WaitAsync(TimeSpan.FromSeconds(2)); // throws TimeoutException when it blocks
        }
        finally
        {
            release.Set();
            holder.Join();
        }
    }

    [Fact]
    public void FujiNet_RefusesSaveStates_WithAReasonInsteadOfAnException()
    {
        using Atari800EmulatorSession session = new();
        using Atari800ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        session.SetFujiNet(true, 0);
        IEmulatorStateController states = vm;
        string file = Path.Combine(Path.GetTempPath(), $"fujinet-{Guid.NewGuid():N}.a8state");

        Assert.False(states.QuickSave());
        Assert.False(states.SaveStateToFile(file));

        Assert.False(File.Exists(file));
        Assert.Equal("Atari800_FujiNetStateUnavailable", Assert.IsAssignableFrom<IEmulatorStateRefusal>(vm).LastStateRefusal);
        Assert.Equal("Atari800_FujiNetStateUnavailable", vm.StatusMessage);
    }

    [Fact]
    public void FujiNet_CanBeDetachedAfterPortBecomesInvalid()
    {
        using Atari800EmulatorSession session = new();
        using Atari800ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        session.SetFujiNet(true, 0);
        vm.FujiNetPort = 0;

        Assert.True(vm.SetExpansionAttached("fujinet", false));
        Assert.False(session.FujiNetAttached);
        Assert.False(vm.SetExpansionAttached("fujinet", true));
    }

    [Theory]
    [InlineData("atari800xl-ntsc")]
    [InlineData("atari800xl-pal")]
    [InlineData("atari800-altirra")]
    [InlineData("atari800-osb")]
    [InlineData("atari800-osa-pal")]
    [InlineData("atari65xe-pal")]
    public void Atari800EmulatorSession_BootsAndRendersRaster_WithLocalOrSyntheticRoms(string profileId)
    {
        Atari800Profile profile = Atari800Profile.FindById(profileId)!;
        using Atari800EmulatorSession session = new();
        session.Reconfigure(profile);

        if (session.HasValidRoms)
        {
            Assert.True(session.EnsureInitialized());
            Assert.True(session.IsInitialized);
            Assert.Contains(session.RomSourceDescription, profile.OsRomFileNames);

            // Oryginalny OS XL otwiera ekran dopiero po ~80-95 klatkach (testy ROM/RAM).
            for (int i = 0; i < 150; i++)
            {
                _ = session.StepAndPublishFrame();
            }

            long version = -1;
            uint[] pixels = [];
            Assert.True(session.TryCopyPublishedFrame(ref version, ref pixels, out int width, out int height));
            Assert.Equal(Atari800EmulatorSession.FrameWidth, width);
            Assert.Equal(Atari800EmulatorSession.FrameHeight, height);
            Assert.Equal(width * height, pixels.Length);
            Assert.True(session.TotalCycles >= profile.CyclesPerFrame);

            uint firstPixel = pixels[0];
            bool hasNonUniformPixels = Array.Exists(pixels, p => p != firstPixel);
            Assert.True(hasNonUniformPixels, $"Expected non-uniform ANTIC/GTIA raster output for {profile.DisplayName}.");

            short[] pcm = new short[735];
            int read = session.ReadAudioSamples(pcm);
            Assert.True(read > 0);
        }

        // Synthetic fallback boot always works even without ROM files on disk
        (byte[] synthOs, byte[]? synthBasic) = CreateSyntheticRoms(profile);
        session.ReconfigureWithRoms(profile, synthOs, synthBasic);
        Assert.True(session.HasValidRoms);
        Assert.True(session.EnsureInitialized());
        _ = session.StepAndPublishFrame();

        long synthVersion = -1;
        uint[] synthPixels = [];
        Assert.True(session.TryCopyPublishedFrame(ref synthVersion, ref synthPixels, out int sw, out int sh));
        Assert.Equal(320, sw);
        Assert.Equal(192, sh);
        Assert.True(session.TotalCycles >= profile.CyclesPerFrame);
    }

    [Fact]
    public void Atari800ViewModel_PowerStartStopResetAndConsoleKeys_TransitionCleanly()
    {
        using Atari800EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using Atari800ViewModel vm = new(session, settings, loc);
        Assert.Equal("Atari 800 · MOS 6502 Monitor", vm.Debugger.Title);
        loc.SetLanguage("pl-PL");
        Assert.Equal("Atari 800 · monitor MOS 6502", vm.Debugger.Title);
        loc.SetLanguage("en-US");
        Assert.Equal("Atari 800 · MOS 6502 Monitor", vm.Debugger.Title);

        if (!session.HasValidRoms)
        {
            (byte[] os, byte[]? basic) = CreateSyntheticRoms(Atari800Profile.Atari800XlNtsc);
            session.ReconfigureWithRoms(Atari800Profile.Atari800XlNtsc, os, basic);
        }

        IEmulatorRuntimeController runtime = Assert.IsAssignableFrom<IEmulatorRuntimeController>(vm);
        Assert.Equal("atari800", runtime.MachineId);
        Assert.True(runtime.IsPoweredOn);
        Assert.True(runtime.GetStatus().IsPoweredOn);
        Assert.False(runtime.LoadTape("dummy.cas"));
        Assert.False(runtime.TapeControl("play"));

        Assert.True(runtime.Start());
        Assert.True(runtime.IsRunning);

        Assert.True(runtime.Stop());
        Assert.False(runtime.IsRunning);
        Assert.True(runtime.IsPoweredOn);

        Assert.True(runtime.Start());
        Assert.True(runtime.IsRunning);

        Assert.True(runtime.PowerOff());
        Assert.False(runtime.IsPoweredOn);
        Assert.False(runtime.IsRunning);
        Assert.Null(vm.ScreenImage);
        Assert.False(runtime.GetStatus().IsPoweredOn);
        Assert.False(runtime.Reset());
        Assert.True(runtime.Stop());

        Assert.True(runtime.PowerOn());
        Assert.True(runtime.IsPoweredOn);
        Assert.True(runtime.IsRunning);
        Assert.True(runtime.Reset());

        Assert.True(runtime.SendText("PRINT 2+2\r"));
        vm.CommandInputText = "LIST";
        vm.SendCommandTextCommand.Execute(null);
        Assert.Equal(string.Empty, vm.CommandInputText);

        vm.IsStartPressed = true;
        vm.IsSelectPressed = true;
        vm.IsOptionPressed = true;
        loc.SetLanguage("pl-PL");
        vm.ConsoleResetCommand.Execute(null);
        Assert.Equal("Reset systemu", vm.StatusMessage);
        vm.IsStartPressed = false;
        vm.IsSelectPressed = false;
        vm.IsOptionPressed = false;
        loc.SetLanguage("en-US");
        vm.StepSingleFrameForTest();
    }

    [Fact]
    public void Atari800ViewModel_AllSixContracts_WorkEndToEnd()
    {
        using Atari800EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        FakeGamepadInputService gamepad = new();
        using Atari800ViewModel vm = new(session, settings, loc, gamepad);

        if (!session.HasValidRoms)
        {
            (byte[] os, byte[]? basic) = CreateSyntheticRoms(Atari800Profile.Atari800XlNtsc);
            session.ReconfigureWithRoms(Atari800Profile.Atari800XlNtsc, os, basic);
        }

        // 1. IEmulatorRuntimeController
        IEmulatorRuntimeController runtime = Assert.IsAssignableFrom<IEmulatorRuntimeController>(vm);
        Assert.Equal("atari800", runtime.MachineId);
        Assert.True(runtime.IsPoweredOn);

        // 2. IEmulatorDisplayOptions
        IEmulatorDisplayOptions displayOptions = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(vm);
        Assert.Equal(MonitorPhosphorMode.Color, displayOptions.PhosphorMode);
        Assert.False(displayOptions.ShowScanlines);
        displayOptions.PhosphorMode = MonitorPhosphorMode.Green;
        displayOptions.ShowScanlines = true;
        Assert.Equal(MonitorPhosphorMode.Green, vm.PhosphorMode);
        Assert.True(vm.ShowScanlines);

        // 3. IEmulatorProfileSelector
        IEmulatorProfileSelector profileSelector = Assert.IsAssignableFrom<IEmulatorProfileSelector>(vm);
        Assert.Equal("atari800xl-ntsc", profileSelector.SelectedProfileId);
        Assert.Equal(
            ["atari800xl-ntsc", "atari800xl-pal", "atari130xe-ntsc", "atari130xe-pal", "atari65xe-pal", "atari800-altirra", "atari800-osb", "atari800-osa-pal"],
            profileSelector.AvailableProfileIds);
        Assert.False(profileSelector.SelectProfile("invalid-profile"));
        Assert.True(profileSelector.SelectProfile("atari800xl-pal"));
        Assert.Equal("atari800xl-pal", profileSelector.SelectedProfileId);
        Assert.True(settings.Current.MachineProfiles.TryGetValue("atari800", out string? persisted));
        Assert.Equal("atari800xl-pal", persisted);

        using Atari800EmulatorSession restoredSession = new();
        using Atari800ViewModel restoredVm = new(restoredSession, settings, loc);
        Assert.Equal("atari800xl-pal", restoredVm.SelectedProfileId);

        // Switch back to synthetic/local NTSC for capture/state/debugger tests
        if (!session.HasValidRoms)
        {
            (byte[] os, byte[]? basic) = CreateSyntheticRoms(Atari800Profile.Atari800XlNtsc);
            session.ReconfigureWithRoms(Atari800Profile.Atari800XlNtsc, os, basic);
        }
        else
        {
            Assert.True(profileSelector.SelectProfile("atari800xl-ntsc"));
        }

        // 4. IEmulatorCaptureController
        IEmulatorCaptureController capture = Assert.IsAssignableFrom<IEmulatorCaptureController>(vm);
        Assert.False(capture.IsRecordingWav);
        Assert.False(capture.SaveScreenshotToFile(string.Empty));

        string tempDir = Path.Combine(Path.GetTempPath(), $"wpfapp4-atari-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string wavPath = Path.Combine(tempDir, "pokey.wav");
            Assert.True(capture.StartWavRecording(wavPath));
            Assert.True(capture.IsRecordingWav);
            vm.StepSingleFrameForTest();
            short[] pcm = new short[735];
            _ = session.ReadAudioSamples(pcm);
            string? stoppedWav = capture.StopWavRecording();
            Assert.Equal(Path.GetFullPath(wavPath), stoppedWav);
            Assert.False(capture.IsRecordingWav);
            byte[] wavBytes = File.ReadAllBytes(wavPath);
            Assert.True(wavBytes.Length >= 44);
            Assert.Equal("RIFF"u8.ToArray(), wavBytes[..4]);

            string pngPath = Path.Combine(tempDir, "atari.png");
            Assert.True(capture.SaveScreenshotToFile(pngPath));
            byte[] pngBytes = File.ReadAllBytes(pngPath);
            Assert.True(pngBytes.Length > 8);
            Assert.Equal([0x89, 0x50, 0x4E, 0x47], pngBytes[..4]);

            // 5. IEmulatorStateController
            IEmulatorStateController stateController = Assert.IsAssignableFrom<IEmulatorStateController>(vm);
            Assert.Equal(".ataristate", stateController.StateFileExtension);
            Assert.False(stateController.HasQuickSave);
            Assert.False(stateController.QuickLoad());

            vm.StepSingleFrameForTest();
            long savedCycles = session.TotalCycles;
            Assert.True(stateController.QuickSave());
            Assert.True(stateController.HasQuickSave);

            vm.StepSingleFrameForTest();
            Assert.True(session.TotalCycles > savedCycles);
            Assert.True(stateController.QuickLoad());
            Assert.Equal(savedCycles, session.TotalCycles);

            string statePath = Path.Combine(tempDir, "snapshot.ataristate");
            Assert.True(stateController.SaveStateToFile(statePath));
            Assert.True(File.Exists(statePath));
            vm.StepSingleFrameForTest();
            Assert.True(stateController.LoadStateFromFile(statePath));
            Assert.Equal(savedCycles, session.TotalCycles);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }

        // 6. IEmulatorDebuggerController
        IEmulatorDebuggerController debugger = Assert.IsAssignableFrom<IEmulatorDebuggerController>(vm);
        Assert.Equal("MOS 6502", debugger.CpuArchitecture);
        Assert.False(debugger.IsDebuggerOpen);
        debugger.IsDebuggerOpen = true;
        Assert.True(vm.ShowDebugger);

        IReadOnlyList<CpuRegisterSnapshot> regs = debugger.ReadRegisters();
        string[] expectedRegs = ["PC", "A", "X", "Y", "SP", "P"];
        Assert.Equal(expectedRegs.Length, regs.Count);
        foreach (string regName in expectedRegs)
        {
            Assert.Contains(regs, r => r.Name == regName);
        }

        byte[] mem = debugger.ReadMemory(0x0400, 16);
        Assert.Equal(16, mem.Length);

        ushort pc = (ushort)regs.First(r => r.Name == "PC").Value;
        string disasm = debugger.DisassembleAt(pc, 4);
        Assert.False(string.IsNullOrWhiteSpace(disasm));
        Assert.Equal(4, disasm.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);

        long cyclesBeforeStep = session.TotalCycles;
        debugger.StepInstruction();
        Assert.True(session.TotalCycles > cyclesBeforeStep);

        Assert.True(debugger.ToggleBreakpoint(0xE010));
        Assert.True(debugger.ToggleBreakpoint(0xE002));
        Assert.Equal([0xE002, 0xE010], debugger.GetBreakpoints());
        Assert.False(debugger.ToggleBreakpoint(0xE002));
        Assert.Equal([0xE010], debugger.GetBreakpoints());
        debugger.ClearBreakpoints();
        Assert.Empty(debugger.GetBreakpoints());

        // Breakpoint hit verification using saved snapshot -> step 1 instruction -> restore -> set BP at next PC
        Atari800SaveState bpSave = session.CaptureSaveState();
        debugger.StepInstruction();
        ushort nextPc = (ushort)debugger.ReadRegisters().First(r => r.Name == "PC").Value;
        session.RestoreSaveState(bpSave);
        Assert.True(debugger.ToggleBreakpoint(nextPc));
        Assert.True(session.StepAndPublishFrame());
        Assert.True(session.BreakpointHit);
        Assert.Equal(nextPc, debugger.ReadRegisters().First(r => r.Name == "PC").Value);
        debugger.ClearBreakpoints();

        // Gamepad mapping onto Joystick Port 1
        gamepad.NextState = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        vm.Controller.PollAndApply();
        Assert.True(vm.Controller.IsGamepadConnected);
        Assert.True(vm.Controller.UpActive);
        Assert.True(vm.Controller.FireActive);
        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystick(1));
    }

    [Fact]
    public void Atari800ControllerViewModel_MapsMultipleSlotsToPort1AndPort2Simultaneously()
    {
        using Atari800EmulatorSession session = new();
        (byte[] os, byte[]? basic) = CreateSyntheticRoms(Atari800Profile.Atari800XlNtsc);
        session.ReconfigureWithRoms(Atari800Profile.Atari800XlNtsc, os, basic);

        StubUserSettingsService settings = new();
        settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["atari800"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });

        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadLeft | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadDown, 0, 0, 0, 0, 0, 0);

        using Atari800ViewModel vm = new(session, settings, new StubLocalizationService(), gamepad);
        vm.Controller.PollAndApply();

        Assert.True(vm.Controller.LeftActive);
        Assert.True(vm.Controller.FireActive);
        Assert.Equal(JoystickButtons.Left | JoystickButtons.Fire, session.GetJoystick(1));
        Assert.Equal(JoystickButtons.Down, session.GetJoystick(2));
    }

    [Fact]
    public void AtariPrinterExpansion_IsExposedAndSurvivesMachineRebuild()
    {
        using Atari800EmulatorSession session = new();
        (byte[] os, byte[]? basic) = CreateSyntheticRoms(Atari800Profile.Atari800XlNtsc);
        session.ReconfigureWithRoms(Atari800Profile.Atari800XlNtsc, os, basic);
        using Atari800ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());

        Assert.Contains("printer-fx80", vm.CopyExpansionIds);
        Assert.True(vm.SetExpansionAttached("printer-fx80", true));
        Assert.Equal("fx80", Assert.IsType<PrinterStatus>(vm.PrinterStatus).ProfileId);
        Assert.Contains(vm.Expansions, item => item.Id == "printer-fx80" && item.IsAttached);

        session.ReconfigureWithRoms(Atari800Profile.Atari800XlNtsc, os, basic);

        Assert.Equal("fx80", Assert.IsType<PrinterStatus>(vm.PrinterStatus).ProfileId);
        Assert.Contains(vm.Expansions, item => item.Id == "printer-fx80" && item.IsAttached);
        Assert.True(vm.SetExpansionAttached("printer-fx80", false));
        Assert.Null(vm.PrinterStatus);
    }

    [Fact]
    public void Atari800ViewModel_AtrDiskAndCartridge_InsertAndEjectCleanly()
    {
        using Atari800EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using Atari800ViewModel vm = new(session, settings, loc);

        if (!session.HasValidRoms)
        {
            (byte[] os, byte[]? basic) = CreateSyntheticRoms(Atari800Profile.Atari800XlNtsc);
            session.ReconfigureWithRoms(Atari800Profile.Atari800XlNtsc, os, basic);
        }

        string tempDir = Path.Combine(Path.GetTempPath(), $"wpfapp4-atari-media-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string atrPath = Path.Combine(tempDir, "dos.atr");
            File.WriteAllBytes(atrPath, CreateSyntheticAtr(sectorCount: 720, sectorSize: 128));

            Assert.True(vm.InsertDisk(atrPath));
            Assert.True(vm.HasDiskInserted);
            Assert.Equal("dos.atr", vm.MountedDiskName);
            Assert.Equal(atrPath, vm.GetStatus().MountedDiskPath);

            Assert.True(vm.EjectDisk());
            Assert.False(vm.HasDiskInserted);
            Assert.Null(vm.GetStatus().MountedDiskPath);

            string romPath = Path.Combine(tempDir, "cart8k.rom");
            File.WriteAllBytes(romPath, CreateSyntheticCartridge8K());
            Assert.True(vm.InsertCartridge(romPath));
            Assert.True(vm.HasCartridgeMounted);
            Assert.Equal("cart8k.rom", vm.MountedCartridgeName);

            Assert.True(vm.EjectCartridge());
            Assert.False(vm.HasCartridgeMounted);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Atari800ViewModel_CasTape_LoadPlayStopRewindAndEjectCleanly()
    {
        using Atari800EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using Atari800ViewModel vm = new(session, settings, loc);

        if (!session.HasValidRoms)
        {
            (byte[] os, byte[]? basic) = CreateSyntheticRoms(Atari800Profile.Atari800XlNtsc);
            session.ReconfigureWithRoms(Atari800Profile.Atari800XlNtsc, os, basic);
        }

        string tempDir = Path.Combine(Path.GetTempPath(), $"wpfapp4-atari-cas-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string casPath = Path.Combine(tempDir, "sample.cas");
            byte[] cas =
            [
                (byte)'F', (byte)'U', (byte)'J', (byte)'I', 0, 0, 0, 0,
                (byte)'b', (byte)'a', (byte)'u', (byte)'d', 0, 0, 0x58, 0x02,
                (byte)'d', (byte)'a', (byte)'t', (byte)'a', 2, 0, 10, 0, 0x55, 0xAA
            ];
            File.WriteAllBytes(casPath, cas);

            Assert.True(vm.LoadTape(casPath));
            Assert.Equal(casPath, vm.GetStatus().MountedTapePath);
            Assert.Equal("Stopped", vm.GetStatus().TapeState);

            Assert.True(vm.TapeControl("play"));
            Assert.Equal("Playing", vm.GetStatus().TapeState);

            Assert.True(vm.TapeControl("stop"));
            Assert.Equal("Stopped", vm.GetStatus().TapeState);

            Assert.True(vm.TapeControl("rewind"));
            Assert.Equal("Stopped", vm.GetStatus().TapeState);

            Assert.False(vm.TapeControl("unknown"));

            Assert.True(vm.TapeControl("eject"));
            Assert.Null(vm.GetStatus().MountedTapePath);
            Assert.Null(vm.GetStatus().TapeState);
            Assert.False(vm.TapeControl("play"));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Atari800ViewModel_FrameBlending_DefaultsTrueAndBlendsConsecutiveFrames()
    {
        using Atari800EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using Atari800ViewModel vm = new(session, settings, loc);

        IEmulatorDisplayOptions display = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(vm);
        Assert.True(display.EnableFrameBlending);

        display.EnableFrameBlending = false;
        Assert.False(vm.EnableFrameBlending);
        display.EnableFrameBlending = true;
        Assert.True(vm.EnableFrameBlending);

        (byte[] os, byte[]? basic) = CreateAlternatingBackgroundRoms(Atari800Profile.Atari800XlNtsc);
        session.ReconfigureWithRoms(Atari800Profile.Atari800XlNtsc, os, basic);

        display.EnableFrameBlending = false;
        vm.StepSingleFrameForTest();
        uint frame1Pixel = ReadCenterScreenPixel(vm);
        vm.StepSingleFrameForTest();
        uint frame2Pixel = ReadCenterScreenPixel(vm);
        Assert.NotEqual(frame1Pixel, frame2Pixel);

        Assert.True(vm.Reset());
        display.EnableFrameBlending = true;
        vm.StepSingleFrameForTest();
        uint firstPresentedPixel = ReadCenterScreenPixel(vm);
        Assert.Equal(frame1Pixel, firstPresentedPixel);

        vm.StepSingleFrameForTest();
        uint blendedPixel = ReadCenterScreenPixel(vm);

        Span<uint> expectedBlended = stackalloc uint[1];
        PngFrameExporter.BlendFrames50([frame1Pixel], [frame2Pixel], expectedBlended);
        Assert.Equal(expectedBlended[0], blendedPixel);
        Assert.NotEqual(frame1Pixel, blendedPixel);
        Assert.NotEqual(frame2Pixel, blendedPixel);
    }

    [Fact]
    public void SaveState_RestoresCartridgeBank()
    {
        Atari800Profile profile = Atari800Profile.Atari800XlNtsc;
        (byte[] os, byte[]? basic) = CreateSyntheticRoms(profile);
        BuiltMachine built = Atari800Machine.CreateXl(os, basic!);
        var bus = (Atari800Bus)built.Devices["bus"];

        byte[] rom = new byte[32768];
        for (int bank = 0; bank < 4; bank++)
        {
            Array.Fill(rom, (byte)bank, bank * 8192, 8192);
        }

        bus.Insert(AtariCartridgeImage.Create(rom, "xegs", forcedType: 12));
        bus.Write(0xD500, 3);
        Atari800SaveState state = Atari800SaveState.Capture(bus, built.Machine.Cpu, profile.Id);

        bus.Write(0xD500, 0);
        Assert.Equal(0, bus.Read(0x8000));

        state.Restore(bus, built.Machine.Cpu);
        Assert.Equal(3, bus.Read(0x8000));
    }

    [Fact]
    public void SaveState_CartridgeMismatch_ThrowsAndLeavesRamUntouched()
    {
        Atari800Profile profile = Atari800Profile.Atari800XlNtsc;
        (byte[] os, byte[]? basic) = CreateSyntheticRoms(profile);
        BuiltMachine built = Atari800Machine.CreateXl(os, basic!);
        var bus = (Atari800Bus)built.Devices["bus"];

        bus.Insert(AtariCartridgeImage.Create(new byte[8192], "cart8k", forcedType: 1));
        Atari800SaveState state = Atari800SaveState.Capture(bus, built.Machine.Cpu, profile.Id);

        bus.Eject(AtariCartridgeSlot.Left);
        bus.Write(0x2000, 0x55);

        Assert.Throws<InvalidDataException>(() => state.Restore(bus, built.Machine.Cpu));
        Assert.Equal(0x55, bus.Read(0x2000));
    }

    [Fact]
    public void SaveState_WrongCpuName_ThrowsAndLeavesRamUntouched()
    {
        Atari800Profile profile = Atari800Profile.Atari800XlNtsc;
        (byte[] os, byte[]? basic) = CreateSyntheticRoms(profile);
        BuiltMachine built = Atari800Machine.CreateXl(os, basic!);
        var bus = (Atari800Bus)built.Devices["bus"];

        Atari800SaveState state = Atari800SaveState.Capture(bus, built.Machine.Cpu, profile.Id);
        Atari800SaveState wrongCpu = state with { Cpu = state.Cpu with { CpuName = "x" } };

        bus.Write(0x2000, 0x55);

        Assert.Throws<ArgumentException>(() => wrongCpu.Restore(bus, built.Machine.Cpu));
        Assert.Equal(0x55, bus.Read(0x2000));
    }

    [Fact]
    public void RemoteJoystick_SurvivesGamepadPollingUntilReleased()
    {
        using Atari800EmulatorSession session = new();
        FakeGamepadInputService gamepad = new();
        using Atari800ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService(), gamepad);
        (byte[] os, byte[]? basic) = CreateSyntheticRoms(Atari800Profile.Atari800XlNtsc);
        session.ReconfigureWithRoms(Atari800Profile.Atari800XlNtsc, os, basic);

        Assert.True(vm.SetJoystick(1, up: true, down: false, left: false, right: false, fire: true));
        vm.Controller.PollAndApply();
        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystick(1));

        Assert.True(vm.SetJoystick(1, false, false, false, false, false));
        vm.Controller.PollAndApply();
        Assert.Equal(JoystickButtons.None, session.GetJoystick(1));
        Assert.False(vm.SetJoystick(9, true, false, false, false, false));
    }

    // KBCODE: na Atari + * < > leżą bez SHIFT (SHIFT+< to CLEAR, SHIFT+> to INSERT).
    [Theory]
    [InlineData('+', 0x06, false)]
    [InlineData('\\', 0x06, true)]
    [InlineData('*', 0x07, false)]
    [InlineData('^', 0x07, true)]
    [InlineData('<', 0x36, false)]
    [InlineData('>', 0x37, false)]
    public void TryMapAscii_UsesAtariShiftLayout(char character, int keyCode, bool shift)
    {
        Assert.True(Atari800Keyboard.TryMapAscii(character, out byte actualCode, out bool actualShift));
        Assert.Equal((byte)keyCode, actualCode);
        Assert.Equal(shift, actualShift);
    }

    [Theory]
    [InlineData("atari800xl-ntsc", "Ready")]
    [InlineData("atari800xl-pal", "Ready")]
    [InlineData("atari65xe-pal", "Ready")]
    [InlineData("atari800-altirra", "Ready")]
    [InlineData("atari800-osb", "Ready")]
    [InlineData("atari800-osa-pal", "Ready")]
    public void LocalRoms_BootToBasic_WithEmptyDrive_AndEvaluateSum(string profileId, string prompt)
    {
        using Atari800EmulatorSession session = new();
        session.Reconfigure(Atari800Profile.FindById(profileId)!);
        if (!session.HasValidRoms)
        {
            return; // ROM-y nie są w repozytorium
        }

        Run(300);
        Assert.DoesNotContain("BOOT ERR", ReadScreen(session), StringComparison.Ordinal);
        Assert.Contains(prompt, ReadScreen(session), StringComparison.OrdinalIgnoreCase);

        session.TypeAscii("PRINT 2+3*4\r");
        Run(120);
        Assert.Contains(" 14 ", ReadScreen(session), StringComparison.Ordinal);

        void Run(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                _ = session.StepAndPublishFrame();
            }
        }
    }

    [Fact]
    public void SaveState_RestoredWhileCartridgeRestartPending_IsNotWiped()
    {
        Atari800Profile profile = Atari800Profile.Atari800XlNtsc;
        (byte[] os, byte[]? basic) = CreateSyntheticRoms(profile);
        BuiltMachine built = Atari800Machine.CreateXl(os, basic!);
        var bus = (Atari800Bus)built.Devices["bus"];
        built.Machine.Run(100, CancellationToken.None);
        bus.Write(0x2000, 0x55);
        Atari800SaveState state = Atari800SaveState.Capture(bus, built.Machine.Cpu, profile.Id);

        bus.RestartAfterCartridgeChange();
        state.Restore(bus, built.Machine.Cpu);
        built.Machine.Run(10, CancellationToken.None);

        Assert.Equal(0x55, bus.Read(0x2000));
    }

    // Tekst z pamięci ekranu (SAVMSC $58), kody wewnętrzne ANTIC przeliczone na ASCII.
    private static string ReadScreen(Atari800EmulatorSession session)
    {
        byte[] pointer = session.ReadMemory(0x58, 2);
        byte[] cells = session.ReadMemory((ushort)(pointer[0] | (pointer[1] << 8)), 40 * 24);
        return new string([.. cells.Select(v => (v & 0x7F) is var c && c < 64 ? (char)(c + 32) : c >= 96 ? (char)c : '.')]);
    }

    [Fact]
    public void TryMapControlChord_MapsLettersAndDigits_ButNotPaletteKey()
    {
        Assert.True(AtariKeyboardBehavior.TryMapControlChord(Key.A, out byte a));
        Assert.Equal(0x3F, a);
        Assert.True(AtariKeyboardBehavior.TryMapControlChord(Key.D1, out byte one));
        Assert.Equal(0x1F, one);
        Assert.False(AtariKeyboardBehavior.TryMapControlChord(Key.K, out _));
        Assert.False(AtariKeyboardBehavior.TryMapControlChord(Key.F1, out _));
    }

    [Fact]
    public void RejectedStateFromOtherProfile_KeepsCurrentMachine()
    {
        using Atari800EmulatorSession session = new();
        (byte[] os, byte[]? basic) = CreateSyntheticRoms(Atari800Profile.Atari800XlNtsc);
        session.ReconfigureWithRoms(Atari800Profile.Atari800XlNtsc, os, basic);
        session.StepAndPublishFrame();

        Atari800SaveState state = session.CaptureSaveState();
        Atari800SaveState rejected = state with
        {
            ProfileId = Atari800Profile.Atari800XlPal.Id,
            Cpu = state.Cpu with { CpuName = "x" },
        };
        long cyclesBefore = session.TotalCycles;
        Assert.True(cyclesBefore > 0);

        Assert.Throws<ArgumentException>(() => session.RestoreSaveState(rejected));

        Assert.Equal(Atari800Profile.Atari800XlNtsc.Id, session.SelectedProfile.Id);
        Assert.Equal(cyclesBefore, session.TotalCycles);
        Assert.Null(session.MountedCartridgePath);
        Assert.True(session.IsInitialized);
    }

    private static uint ReadCenterScreenPixel(Atari800ViewModel vm)
    {
        BitmapSource bitmap = Assert.IsAssignableFrom<BitmapSource>(vm.ScreenImage);
        uint[] pixels = new uint[bitmap.PixelWidth * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        int centerIndex = ((bitmap.PixelHeight / 2) * bitmap.PixelWidth) + (bitmap.PixelWidth / 2);
        return pixels[centerIndex];
    }

    private static (byte[] OsRom, byte[]? BasicRom) CreateAlternatingBackgroundRoms(Atari800Profile profile)
    {
        byte[] os = new byte[profile.OsRomSizeBytes];
        int loopOffset = profile.IsXl ? 0x2000 : 0x0800;

        // $E000: LDA #$00; STA $80; LDA #$40; STA $D40E (enable VBI NMI)
        os[loopOffset + 0x00] = 0xA9;
        os[loopOffset + 0x01] = 0x00;
        os[loopOffset + 0x02] = 0x85;
        os[loopOffset + 0x03] = 0x80;
        os[loopOffset + 0x04] = 0xA9;
        os[loopOffset + 0x05] = 0x40;
        os[loopOffset + 0x06] = 0x8D;
        os[loopOffset + 0x07] = 0x0E;
        os[loopOffset + 0x08] = 0xD4;

        // $E009: LDA $80; STA $D01A (COLBK); JMP $E009
        os[loopOffset + 0x09] = 0xA5;
        os[loopOffset + 0x0A] = 0x80;
        os[loopOffset + 0x0B] = 0x8D;
        os[loopOffset + 0x0C] = 0x1A;
        os[loopOffset + 0x0D] = 0xD0;
        os[loopOffset + 0x0E] = 0x4C;
        os[loopOffset + 0x0F] = 0x09;
        os[loopOffset + 0x10] = 0xE0;

        // $E020 (NMI): LDA $80; EOR #$0E; STA $80; RTI
        os[loopOffset + 0x20] = 0xA5;
        os[loopOffset + 0x21] = 0x80;
        os[loopOffset + 0x22] = 0x49;
        os[loopOffset + 0x23] = 0x0E;
        os[loopOffset + 0x24] = 0x85;
        os[loopOffset + 0x25] = 0x80;
        os[loopOffset + 0x26] = 0x40;

        int vectorOffset = os.Length - 6;
        // NMI -> $E020
        os[vectorOffset + 0] = 0x20;
        os[vectorOffset + 1] = 0xE0;
        // RESET -> $E000
        os[vectorOffset + 2] = 0x00;
        os[vectorOffset + 3] = 0xE0;
        // IRQ -> $E020
        os[vectorOffset + 4] = 0x20;
        os[vectorOffset + 5] = 0xE0;

        byte[]? basic = profile.IsXl ? new byte[Atari800Profile.BasicRomSizeBytes] : null;
        return (os, basic);
    }

    private static (byte[] OsRom, byte[]? BasicRom) CreateSyntheticRoms(Atari800Profile profile)
    {
        byte[] os = new byte[profile.OsRomSizeBytes];
        // Put simple reset loop at $E000 (offset in 16KB XL OS = $2000, in 10KB 800 OS = $0800)
        int loopOffset = profile.IsXl ? 0x2000 : 0x0800;
        os[loopOffset + 0] = 0xA9; // LDA #$34
        os[loopOffset + 1] = 0x34;
        os[loopOffset + 2] = 0x8D; // STA $D01A (COLBK)
        os[loopOffset + 3] = 0x1A;
        os[loopOffset + 4] = 0xD0;
        os[loopOffset + 5] = 0x4C; // JMP $E000
        os[loopOffset + 6] = 0x00;
        os[loopOffset + 7] = 0xE0;

        int vectorOffset = os.Length - 6;
        // NMI, RESET, IRQ -> $E000
        for (int i = 0; i < 6; i += 2)
        {
            os[vectorOffset + i] = 0x00;
            os[vectorOffset + i + 1] = 0xE0;
        }

        byte[]? basic = profile.IsXl ? new byte[Atari800Profile.BasicRomSizeBytes] : null;
        return (os, basic);
    }

    private static byte[] CreateSyntheticAtr(int sectorCount, int sectorSize)
    {
        int dataLen = sectorCount * sectorSize;
        int paragraphs = dataLen / 16;
        byte[] atr = new byte[16 + dataLen];
        atr[0] = 0x96;
        atr[1] = 0x02;
        BinaryPrimitives.WriteUInt16LittleEndian(atr.AsSpan(2, 2), (ushort)(paragraphs & 0xFFFF));
        BinaryPrimitives.WriteUInt16LittleEndian(atr.AsSpan(4, 2), (ushort)sectorSize);
        atr[6] = (byte)((paragraphs >> 16) & 0xFF);
        return atr;
    }

    private static byte[] CreateSyntheticCartridge8K()
    {
        byte[] rom = new byte[8192];
        rom[0x1FFC] = 0x00;
        rom[0x1FFD] = 0xA0;
        rom[0x1FFE] = 0x00;
        rom[0x1FFF] = 0x04; // boot flag
        return rom;
    }
}
