using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using WpfApp4.ViewModels.Emulator;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

public sealed class EmulatorViewModelTests
{
    [Fact]
    public void ConfigurationAppliesRegionAndSidAndRefusesUnknownRom()
    {
        using C64EmulatorSession session = new();
        using EmulatorViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        var preset = C64Configurations.Catalog.Presets.Single(p => p.Id == "c64-ntsc-builtin");
        var configuration = preset with { Parameters = new Dictionary<string, string>
        {
            ["romSet"] = "builtin", ["region"] = "ntsc", ["sid"] = "6581"
        }};
        Assert.True(vm.RomSets.Check("c64", "builtin")!.IsAvailable);
        Assert.True(vm.SetConfiguration(configuration));
        Assert.True(vm.PowerOn());
        Assert.Equal(TvStandard.Ntsc, session.Region);
        Assert.Equal(SidModel.Mos6581, session.SidModel);
        Assert.Equal("builtin", session.SelectedRomSet.Id);
        Assert.Equal(configuration, vm.ActiveConfiguration);

        var invalid = configuration with { Parameters = new Dictionary<string, string> { ["romSet"] = "missing" } };
        Assert.True(vm.SetConfiguration(invalid));
        Assert.True(vm.Reset());
        Assert.NotNull(vm.ConfigurationRefusal);
        Assert.Equal(TvStandard.Ntsc, session.Region);
        Assert.Equal(configuration, vm.ActiveConfiguration);
    }

    [Fact]
    public void RomProviderReportsMissingRolesWithoutLoadingAnotherSet()
    {
        C64RomProvider provider = new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Assert.Equal(3, provider.MissingRoms("open").Count);
        Assert.False(provider.CanLoad("open"));
    }

    [Fact]
    public void ProfileSelectionPersistsRegionAndSidIncludingLegacyBuiltin()
    {
        using C64EmulatorSession session = new();
        session.EnsureInitialized();
        StubUserSettingsService settings = new();
        using EmulatorViewModel vm = new(session, settings, new StubLocalizationService());
        Assert.True(vm.SelectProfile("c64-ntsc-builtin"));
        Assert.True(vm.SelectProfile("builtin"));
        Assert.Equal("c64-ntsc-builtin", settings.Current.MachineProfiles["c64"]);
        Assert.Equal("8580", settings.Current.MachineProfiles["c64.sid"]);
        using C64EmulatorSession restored = new();
        using EmulatorViewModel restoredVm = new(restored, settings, new StubLocalizationService());
        Assert.Equal(TvStandard.Ntsc, restored.Region);
        Assert.Equal(SidModel.Mos8580, restored.SidModel);
    }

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
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) { Current = settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) { Current = UserSettings.CreateDefault(AppTheme.System); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
    }

    private sealed class FakeGamepadInputService : IGamepadInputService
    {
        public GamepadState State { get; set; } = new(false, 0, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        public Dictionary<int, GamepadState> StatesBySlot { get; } = [];
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) =>
            StatesBySlot.TryGetValue(slotIndex, out GamepadState state) ? state with { SlotIndex = slotIndex } : State with { SlotIndex = slotIndex };
        public IReadOnlyList<int> GetConnectedSlots() => State.IsConnected ? [State.SlotIndex] : [];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => true;
    }

    [Fact]
    public void HostPointer_FollowsTheAttachedC64Device()
    {
        using C64EmulatorSession session = new();
        using EmulatorViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());

        Assert.False(vm.HostMouseActive);
        Assert.True(vm.SetExpansionAttached("mouse-1351", true));
        Assert.True(vm.HostMouseActive);
        Assert.False(vm.HostMouseUsesAbsolute);
        vm.HostMouseSync(0, 0);
        vm.HostMouseMove(0.5, 0);
        vm.HostMouseMove(0.5, 0);
        vm.HostMouseButtons(true, false);
        vm.HostMouseButtons(false, false);

        Assert.True(vm.SetExpansionAttached("mouse-1351", false));
        Assert.True(vm.SetExpansionAttached("light-pen", true));
        Assert.True(vm.HostMouseActive);
        Assert.True(vm.HostMouseUsesAbsolute);
        vm.ScreenImage = new WriteableBitmap(384, 272, 96, 96, PixelFormats.Bgra32, null);
        vm.HostMouseAbsolute(ushort.MaxValue, 0, true, false, false);
        vm.HostMouseButtons(false, false);
        Assert.Equal(0, EmulatorViewModel.ToPicturePixel(0, 384));
        Assert.Equal(383, EmulatorViewModel.ToPicturePixel(ushort.MaxValue, 384));
    }

    [Fact]
    public void C64EmulatorSession_StepsFramesAndRendersRasterFrame()
    {
        C64EmulatorSession session = new();
        for (int i = 0; i < 10; i++)
        {
            session.StepFrame();
        }

        uint[] bgra = [];
        (int w, int h, bool updated) = session.CopyFrameBgra(ref bgra);

        Assert.True(updated);
        Assert.Equal(384, w);
        Assert.Equal(272, h);
        Assert.Equal(w * h, bgra.Length);
        Assert.True(session.TotalCycles > 0);
    }

    [Fact]
    public void EmulatorViewModel_SubViewModels_ExposePeripheralsAndPollMappedController()
    {
        C64EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        FakeGamepadInputService gamepad = new()
        {
            State = new GamepadState(
                IsConnected: true,
                SlotIndex: 0,
                Buttons: GamepadButtons.DPadUp | GamepadButtons.A,
                LeftTrigger: 0,
                RightTrigger: 0,
                LeftThumbX: 0,
                LeftThumbY: 0,
                RightThumbX: 0,
                RightThumbY: 0)
        };

        using EmulatorViewModel vm = new(session, settings, loc, gamepad);
        Assert.NotNull(vm.Datassette);
        Assert.NotNull(vm.CartridgeSlot);
        Assert.NotNull(vm.Drive1541);
        Assert.NotNull(vm.Controller);

        vm.StepSingleFrameForTest();
        Assert.True(vm.Controller.IsGamepadConnected);
        Assert.True(vm.Controller.UpActive);
        Assert.True(vm.Controller.FireActive);
        Assert.False(vm.Controller.DownActive);

        // Switch controller to Paddle mode and verify analog dial mapping
        vm.Controller.SelectedMode = C64ControlPortMode.Paddle;
        gamepad.State = gamepad.State with { LeftThumbX = 1.0, Buttons = GamepadButtons.A };
        vm.Controller.PollAndApply();
        Assert.True(vm.Controller.IsPaddleMode);
        Assert.Equal(255, vm.Controller.PaddlePosition);
        Assert.True(vm.Controller.FireActive);

        // Switch region PAL -> NTSC and SID 6581 -> 8580
        vm.SelectedRegion = TvStandard.Ntsc;
        Assert.Equal(TvStandard.Ntsc, session.Region);
        vm.SelectedSidModel = SidModel.Mos8580;
        Assert.Equal(SidModel.Mos8580, session.SidModel);

        // Datassette transport commands do not throw when empty
        vm.Datassette.PlayCommand.Execute(null);
        vm.Datassette.StopCommand.Execute(null);
        vm.Datassette.RewindCommand.Execute(null);
        vm.CartridgeSlot.ResetCartridgeCommand.Execute(null);
        vm.Drive1541.LoadDirectoryCommand.Execute(null);

        // Direct keyboard sink methods forward text and PETSCII special keys cleanly
        vm.SendTextInput("PRINT 2+2");
        vm.SendSpecialKey(0x0D);
        vm.SendSpecialKey(0x11); // Cursor Down
        vm.SendSpecialKey(0x14); // DEL
        vm.SendRestoreKey();
        vm.StepSingleFrameForTest();
    }

    [Fact]
    public void MediaControls_IgnoreEmptyDropsAndStartIdle()
    {
        using EmulatorViewModel vm = new(new C64EmulatorSession(), new StubUserSettingsService(), new StubLocalizationService(), new FakeGamepadInputService());

        vm.Datassette.DropTapeCommand.Execute(null);
        vm.CartridgeSlot.DropCartridgeCommand.Execute(string.Empty);
        vm.Drive1541.DropDiskCommand.Execute(null);

        Assert.False(vm.Datassette.IsMoving);
        Assert.Equal(WpfApp4.Emu.Devices.Fdc.DriveActivity.Idle, vm.Datassette.Activity);
        Assert.Equal(WpfApp4.Emu.Devices.Fdc.DriveActivity.Idle, vm.Drive1541.Activity);
    }

    [Fact]
    public async Task WinMmAudioStreamPlayer_ResolvesSettingsDeviceScalesVolumeAndSyncsWithEmulator()
    {
        Assert.Equal(WinMmPcmPlayer.WaveMapper, WinMmPcmPlayer.ResolveDeviceId(IAudioDeviceService.DefaultDeviceId));
        Assert.Equal(WinMmPcmPlayer.WaveMapper, WinMmPcmPlayer.ResolveDeviceId(null));
        Assert.Equal(2u, WinMmPcmPlayer.ResolveDeviceId("winmm:2"));
        Assert.Equal(WinMmPcmPlayer.WaveMapper, WinMmPcmPlayer.ResolveDeviceId("invalid"));

        short[] samples = [10000, -10000, 2000];
        WinMmPcmPlayer.ApplyVolume(samples, volumePercent: 50, muted: false);
        Assert.Equal(5000, samples[0]);
        Assert.Equal(-5000, samples[1]);
        Assert.Equal(1000, samples[2]);

        WinMmPcmPlayer.ApplyVolume(samples, volumePercent: 80, muted: true);
        Assert.All(samples, s => Assert.Equal(0, s));

        C64EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using EmulatorViewModel vm = new(session, settings, loc);

        Assert.Equal("SID • 80%", vm.AudioBadgeText);

        await settings.SaveAsync(settings.Current with { AudioDeviceId = "winmm:1", AudioVolumePercent = 45, AudioMuted = false });
        Assert.Equal("SID • 45%", vm.AudioBadgeText);

        await settings.SaveAsync(settings.Current with { AudioMuted = true });
        Assert.Equal("SID • Muted", vm.AudioBadgeText);

        // Speed mode selector defaults to 100% and switches to Unlimited cleanly
        Assert.Equal(2, vm.AvailableSpeedModes.Count);
        Assert.Equal(EmulatorSpeedMode.Realtime100, vm.SelectedSpeedMode?.Mode);
        vm.SelectedSpeedMode = vm.AvailableSpeedModes[1];
        Assert.Equal(EmulatorSpeedMode.Unlimited, vm.SelectedSpeedMode?.Mode);
        vm.SelectedSpeedMode = vm.AvailableSpeedModes[0];
        Assert.Equal(EmulatorSpeedMode.Realtime100, vm.SelectedSpeedMode?.Mode);

        // Verify SID produces samples from session without throwing
        session.EnsureInitialized();
        session.StepFrame();
        short[] pcm = new short[882];
        int read = session.ReadAudioSamples(pcm);
        Assert.True(read > 0);
    }

    [Fact]
    public void SaveStates_Screenshot_WavRecorder_AndDebugger6502_WorkEndToEnd()
    {
        C64EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using EmulatorViewModel vm = new(session, settings, loc);

        session.EnsureInitialized();
        session.StepFrame();

        // 1. Quick Save (F5) / Quick Load (F9) + Binary Serialization Round-Trip
        Assert.False(vm.HasQuickSave);
        vm.QuickSaveCommand.Execute(null);
        Assert.True(vm.HasQuickSave);

        C64SaveState captured = session.CaptureSaveState();
        byte[] serialized = captured.Serialize();
        C64SaveState roundTripped = C64SaveState.Deserialize(serialized);
        Assert.Equal(captured.TotalCycles, roundTripped.TotalCycles);
        Assert.Equal(captured.Region, roundTripped.Region);
        Assert.Equal(captured.SidModel, roundTripped.SidModel);

        session.StepFrame();
        Assert.True(session.TotalCycles > captured.TotalCycles);
        vm.QuickLoadCommand.Execute(null);
        Assert.Equal(captured.TotalCycles, session.TotalCycles);

        // 2. 6502 Disassembler & Debugger
        vm.ShowDebugger = true;
        Assert.Contains("PC:$", vm.Debugger.RegistersSummary, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(vm.Debugger.DisassemblyText));
        Assert.Contains("$0400:", vm.Debugger.MemoryHexDump, StringComparison.Ordinal);

        long cyclesBefore = session.TotalCycles;
        vm.Debugger.StepInstructionCommand.Execute(null);
        Assert.True(session.TotalCycles > cyclesBefore);

        vm.Debugger.BreakpointAddressHex = "FCE2";
        vm.Debugger.ToggleBreakpointCommand.Execute(null);
        Assert.Contains("$FCE2", vm.Debugger.BreakpointsSummary, StringComparison.Ordinal);
        vm.Debugger.ClearBreakpointsCommand.Execute(null);
        Assert.Equal("—", vm.Debugger.BreakpointsSummary);

        // 3. PNG Screenshot & WAV Audio Recorder
        string tempDir = Path.Combine(Path.GetTempPath(), $"WpfApp4EmuTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string pngPath = Path.Combine(tempDir, "frame.png");
            Assert.True(vm.SaveScreenshotToFile(pngPath));
            byte[] pngBytes = File.ReadAllBytes(pngPath);
            Assert.True(pngBytes.Length > 64);
            Assert.Equal(0x89, pngBytes[0]); // PNG signature
            Assert.Equal((byte)'P', pngBytes[1]);

            string wavPath = Path.Combine(tempDir, "sid.wav");
            session.StartWavRecording(wavPath);
            Assert.True(session.IsRecordingWav);
            session.StepFrame();
            short[] buf = new short[882];
            _ = session.ReadAudioSamples(buf);
            session.StopWavRecording();
            Assert.False(session.IsRecordingWav);

            byte[] wavBytes = File.ReadAllBytes(wavPath);
            Assert.True(wavBytes.Length > 44);
            Assert.Equal("RIFF"u8.ToArray(), wavBytes[..4]);
            Assert.Equal("WAVE"u8.ToArray(), wavBytes[8..12]);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void EmulatorViewModel_RomSetSelection_ExposesSetsAndRejectsUnavailableFiles()
    {
        Assert.Equal(3, C64EmulatorSession.AvailableRomSets.Count);
        Assert.Equal("original", C64EmulatorSession.AvailableRomSets[0].Id);
        Assert.Equal("open", C64EmulatorSession.AvailableRomSets[1].Id);
        Assert.Equal("builtin", C64EmulatorSession.AvailableRomSets[2].Id);

        C64EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using EmulatorViewModel vm = new(session, settings, loc);

        Assert.Same(C64EmulatorSession.AvailableRomSets, vm.AvailableRomSets);
        Assert.Equal(C64EmulatorSession.CanLoadRomSet(C64EmulatorSession.AvailableRomSets[0])
            ? C64EmulatorSession.AvailableRomSets[0] : C64EmulatorSession.AvailableRomSets[2], vm.SelectedRomSet);
        Assert.Equal(session.SelectedRomSet, vm.SelectedRomSet);

        C64RomSetProfile builtIn = C64EmulatorSession.AvailableRomSets[2];
        Assert.Equal("Built-in Test ROM", builtIn.DisplayName);
        vm.SelectedRomSet = builtIn;

        Assert.Equal(builtIn, session.SelectedRomSet);
        Assert.False(session.UsingRealRoms);
        Assert.Equal("Built-in Test ROM", session.RomSourceDescription);

        // Verify Built-in Test ROM configures VIC-II ($D016/$D018) and renders white 'HELLO' pixels
        _ = session.StepAndPublishFrame();
        _ = session.StepAndPublishFrame();
        long ver = -1;
        uint[] frame = [];
        Assert.True(session.TryCopyPublishedFrame(ref ver, ref frame, out int w, out int h));
        Assert.True(w > 0 && h > 0);
        int whitePixels = frame.Count(px => px == 0xFFFFFFFFu);
        Assert.True(whitePixels > 50, $"Expected Built-in Test ROM to render visible white 'HELLO' glyphs, found {whitePixels} white pixels.");

        C64RomSetProfile openSource = C64EmulatorSession.AvailableRomSets[1];
        Assert.Equal("Open-Source ROMs", openSource.DisplayName);
        vm.SelectedRomSet = openSource;

        Assert.Equal(C64EmulatorSession.CanLoadRomSet(openSource) ? openSource : builtIn, session.SelectedRomSet);
        Assert.True(session.IsInitialized);
    }

    [Fact]
    public void SidModelChoice_IsSavedAndRestoredIndependentlyOfRegion()
    {
        StubUserSettingsService settings = new();
        StubLocalizationService localization = new();
        using (EmulatorViewModel first = new(new C64EmulatorSession(), settings, localization))
        {
            Assert.True(first.SelectProfile("builtin"));
            first.SelectedSidModel = SidModel.Mos8580;
        }

        Assert.Equal("8580", settings.Current.MachineProfiles["c64.sid"]);
        using C64EmulatorSession session = new();
        using EmulatorViewModel restored = new(session, settings, localization);
        Assert.Equal(TvStandard.Pal, restored.SelectedRegion);
        Assert.Equal(SidModel.Mos8580, restored.SelectedSidModel);
        Assert.Equal(SidModel.Mos8580, session.SidModel);
    }

    [Fact]
    public void EmulatorViewModel_PowerAndExecutionLifecycle_ControlsStateAndRuntimeStatus()
    {
        C64EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using EmulatorViewModel vm = new(session, settings, loc);

        Assert.True(vm.IsPoweredOn);
        Assert.True(vm.GetStatus().IsPoweredOn);
        Assert.False(vm.IsRunning);

        Assert.True(vm.Start());
        Assert.True(vm.IsRunning);
        Assert.True(vm.GetStatus().IsRunning);

        Assert.True(vm.Stop());
        Assert.False(vm.IsRunning);
        Assert.True(vm.IsPoweredOn);
        Assert.False(vm.GetStatus().IsRunning);

        Assert.True(vm.PowerOff());
        Assert.False(vm.IsPoweredOn);
        Assert.False(vm.IsRunning);
        Assert.False(vm.IsBooting);
        Assert.Null(vm.ScreenImage);
        Assert.False(vm.GetStatus().IsPoweredOn);
        Assert.False(vm.GetStatus().IsRunning);

        Assert.False(vm.Reset());
        Assert.True(vm.Stop());
        Assert.False(vm.IsPoweredOn);
        Assert.False(vm.IsRunning);

        Assert.True(vm.PowerOn());
        Assert.True(vm.IsPoweredOn);
        Assert.True(vm.IsRunning);
        Assert.True(vm.GetStatus().IsPoweredOn);
        Assert.True(vm.GetStatus().IsRunning);
        Assert.True(vm.Reset());

        vm.TogglePowerCommand.Execute(null);
        Assert.False(vm.IsPoweredOn);
        Assert.False(vm.IsRunning);

        Assert.True(vm.Start());
        Assert.True(vm.IsPoweredOn);
        Assert.True(vm.IsRunning);
    }

    [Fact]
    public async Task EmulatorViewModel_Phase1Contracts_CaptureDisplayAndProfilePersistenceWork()
    {
        C64EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using EmulatorViewModel vm = new(session, settings, loc);

        IEmulatorCaptureController capture = Assert.IsAssignableFrom<IEmulatorCaptureController>(vm);
        IEmulatorDisplayOptions display = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(vm);
        IEmulatorProfileSelector profiles = Assert.IsAssignableFrom<IEmulatorProfileSelector>(vm);
        IEmulatorStateController stateController = Assert.IsAssignableFrom<IEmulatorStateController>(vm);
        Assert.Equal(".c64state", stateController.StateFileExtension);
        IEmulatorDebuggerController debuggerController = Assert.IsAssignableFrom<IEmulatorDebuggerController>(vm);
        Assert.Equal("MOS 6502", debuggerController.CpuArchitecture);

        // IEmulatorProfileSelector + persistence to UserSettings.MachineProfiles["c64"]
        Assert.Equal($"c64-pal-{session.SelectedRomSet.Id}", profiles.SelectedProfileId);
        Assert.Equal(["c64-pal-original", "c64-pal-open", "c64-pal-builtin", "c64-ntsc-original", "c64-ntsc-open", "c64-ntsc-builtin"], profiles.AvailableProfileIds);
        Assert.False(profiles.SelectProfile("nonexistent"));
        Assert.True(profiles.SelectProfile("builtin"));
        Assert.Equal("c64-pal-builtin", profiles.SelectedProfileId);
        await Task.Delay(20);
        Assert.True(settings.Current.MachineProfiles.TryGetValue("c64", out string? savedProfileId));
        Assert.Equal("c64-pal-builtin", savedProfileId);

        // Restoring saved profile from UserSettings on construction
        C64EmulatorSession restoredSession = new();
        using EmulatorViewModel restoredVm = new(restoredSession, settings, loc);
        Assert.Equal("c64-pal-builtin", restoredVm.SelectedProfileId);
        Assert.Equal("builtin", restoredSession.SelectedRomSet.Id);

        // IEmulatorDisplayOptions
        Assert.Equal(MonitorPhosphorMode.Color, display.PhosphorMode);
        Assert.False(display.ShowScanlines);
        vm.StepSingleFrameForTest();
        display.PhosphorMode = MonitorPhosphorMode.Amber;
        display.ShowScanlines = true;
        Assert.Equal(MonitorPhosphorMode.Amber, display.PhosphorMode);
        Assert.True(display.ShowScanlines);

        // IEmulatorCaptureController (PNG + WAV)
        string tempDir = Path.Combine(Path.GetTempPath(), $"WpfApp4C64Cap_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string pngPath = Path.Combine(tempDir, "c64-amber.png");
            Assert.True(capture.SaveScreenshotToFile(pngPath));
            byte[] pngBytes = File.ReadAllBytes(pngPath);
            Assert.True(pngBytes.Length > 64);
            Assert.Equal(0x89, pngBytes[0]);

            string wavPath = Path.Combine(tempDir, "c64-vm.wav");
            Assert.False(capture.IsRecordingWav);
            Assert.True(capture.StartWavRecording(wavPath));
            Assert.True(capture.IsRecordingWav);
            session.StepFrame();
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
    public void EmulatorControllerViewModel_MapsMultipleSlotsToPort1AndPort2Simultaneously()
    {
        using C64EmulatorSession session = new();
        session.EnsureInitialized();
        StubUserSettingsService settings = new();
        settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["c64"] =
                [
                    new GamepadPortAssignment(2, 0),
                    new GamepadPortAssignment(1, 1)
                ]
            }
        });

        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using EmulatorViewModel vm = new(session, settings, new StubLocalizationService(), gamepad);
        vm.Controller.SelectedPort = 2;
        vm.Controller.SetRemoteJoystick(1, JoystickButtons.Fire);
        vm.Controller.PollAndApply();

        Assert.True(vm.Controller.IsGamepadConnected);
        Assert.True(vm.Controller.UpActive);
        Assert.True(vm.Controller.FireActive);
        Assert.False(vm.Controller.RightActive);
        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystick(2));
        Assert.Equal(JoystickButtons.Right | JoystickButtons.Fire, session.GetJoystick(1));
    }
}
