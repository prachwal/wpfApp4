using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Kaypro;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Modules.Kaypro.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Kaypro.Tests;

public sealed class KayproViewModelTests
{
    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged;
        public string GetString(string key) => key;
        public string Format(string key, params object[] args)
        {
            if (key == "Debugger_Z80TitleFormat")
            {
                string title = CurrentCulture.TwoLetterISOLanguageName == "pl" ? "monitor Z80" : "Z80 Monitor";
                return $"{args[0]} · {title}";
            }

            return $"{key}:{string.Join(",", args)}";
        }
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

    [Fact]
    public void KayproModule_RegistersServicesNavigationAndCommands()
    {
        KayproModule module = new();
        Assert.Equal("kaypro", module.Id);
        Assert.Equal("Kaypro II / 4", module.Name);
        Assert.Equal(61, module.Order);

        IReadOnlyList<ModuleNavigationDescriptor> nav = module.GetNavigationItems();
        Assert.Single(nav);
        Assert.Equal("kaypro", nav[0].Id);
        Assert.Equal("Nav_Kaypro", nav[0].LabelKey);
        Assert.Equal("\uE7F8", nav[0].Glyph);
        Assert.Equal(typeof(KayproViewModel), nav[0].ViewModelType);
        Assert.Equal(61, nav[0].Order);

        IReadOnlyList<Uri> resources = module.GetResourceDictionaryUris();
        Assert.Single(resources);
        Assert.Equal(
            "pack://application:,,,/WpfApp4.Modules.Kaypro;component/Resources/KayproTemplates.xaml",
            resources[0].OriginalString);

        ServiceCollection services = new();
        IConfiguration config = new ConfigurationBuilder().Build();
        services.AddSingleton<IUserSettingsService, StubUserSettingsService>();
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        services.AddSingleton<INavigationService, StubNavigationService>();
        module.RegisterServices(services, config);

        using ServiceProvider sp = services.BuildServiceProvider();
        KayproViewModel vm = sp.GetRequiredService<KayproViewModel>();
        IEmulatorRuntimeController controller = sp.GetRequiredService<IEmulatorRuntimeController>();
        Assert.Same(vm, controller);

        StubCommandRegistry commands = new();
        module.RegisterCommands(commands, sp);
        Assert.Single(commands.Items);
        Assert.Equal("nav.kaypro", commands.Items[0].Id);
        Assert.Equal(string.Empty, commands.Items[0].ShortcutGesture);
    }

    [Fact]
    public void ConfigurationAppliesSelectedRomAndRefusesMissingFiles()
    {
        string rom = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(rom, new byte[KayproMachine.Kaypro4RomSize]);
            IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["Emulation:KayproRomPath"] = rom }).Build();
            using KayproEmulatorSession session = new(config);
            using KayproViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
            Assert.True(vm.RomSets.Check("kaypro-4", "232")!.IsAvailable);
            Assert.True(vm.SetConfiguration(KayproConfigurations.For(KayproProfile.Kaypro4Rom)));
            Assert.True(vm.Reset());
            Assert.Equal(KayproProfile.Kaypro4Rom, session.SelectedProfile);
            Assert.Equal("kaypro-4", vm.ActiveConfiguration!.BoardKey);

            File.WriteAllBytes(rom, [0]);
            Assert.True(vm.SetConfiguration(KayproConfigurations.For(KayproProfile.Kaypro2Rom)));
            Assert.True(vm.Reset());
            Assert.NotNull(vm.ConfigurationRefusal);
            Assert.Equal(KayproProfile.Kaypro4Rom, session.SelectedProfile);
        }
        finally
        {
            File.Delete(rom);
        }
    }

    [Fact]
    public void KayproEmulatorSession_BootsToKayproIIBanner_AndRendersBgra32Framebuffer()
    {
        using KayproEmulatorSession session = new();
        Assert.True(session.EnsureInitialized());
        Assert.True(session.HasValidRoms);
        Assert.Equal("kaypro2-builtin", session.SelectedProfile.Id);

        _ = session.StepAndPublishFrame();

        string screenText = session.ReadScreenText();
        Assert.Contains("KAYPRO II", screenText, StringComparison.Ordinal);

        long version = -1;
        uint[] pixels = [];
        Assert.True(session.TryCopyPublishedFrame(ref version, ref pixels, out int width, out int height));
        Assert.Equal(640, width);
        Assert.Equal(240, height);
        Assert.Equal(width * height, pixels.Length);

        uint firstPixel = pixels[0];
        Assert.Contains(pixels, p => p != firstPixel);

        // Also verify built-in 8x10 fallback font produces valid non-uniform raster output
        KayproVideo video = new();
        byte[] banner = "KAYPRO II"u8.ToArray();
        for (int i = 0; i < banner.Length; i++)
        {
            video.Write((uint)i, banner[i]);
        }

        uint[] fallbackPixels = new uint[KayproVideo.FrameWidth * KayproVideo.FrameHeight];
        _ = video.RenderFrame(fallbackPixels, KayproFont.CreateFallbackFont());
        Assert.Contains(fallbackPixels, p => p != fallbackPixels[0]);
    }

    [Fact]
    public void KayproBell_Generates44100HzPcmSamples_WhenBellTransmitted()
    {
        KayproBell bell = new(KayproProfile.DefaultClockHz);
        Assert.Equal(44_100, bell.SampleRate);

        bell.Transmit(0x07);
        bell.Advance(KayproProfile.DefaultClockHz / 60);

        short[] pcm = new short[735];
        int read = bell.ReadSamples(pcm);
        Assert.True(read > 0);
        Assert.Contains(pcm[..read], sample => sample != 0);
    }

    [Fact]
    public async Task KayproViewModel_ExposesThePrinterToMcpAndTheCommands()
    {
        using KayproEmulatorSession session = new();
        using KayproViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        Assert.True(session.EnsureInitialized());
        IEmulatorPrinterController printer = Assert.IsAssignableFrom<IEmulatorPrinterController>(vm);
        Assert.Empty(printer.SavePrintout(Path.Combine(Path.GetTempPath(), "kaypro-vm-never-written.png")));
        foreach (byte value in "HI"u8)
        {
            session.PrinterDeviceForTests.WriteData(value);
            session.PrinterDeviceForTests.SetStrobe(true);
            session.PrinterDeviceForTests.SetStrobe(false);
        }

        Assert.Equal(2, printer.PrinterStatus?.BytesReceived);
        Assert.Equal("Kaypro_PrinterStatus:2", vm.PrinterStatusText);

        // The printout tab: the Kaypro's printer is always cabled, so the tab is there and draws what was printed.
        vm.Printout.SelectPrintoutCommand.Execute(null);
        await vm.Printout.RefreshAsync();
        Assert.True(vm.Printout.IsAvailable);
        Assert.Single(vm.Printout.Pages);
        Assert.Equal(new byte[] { (byte)'H', (byte)'I' }, printer.RawPrintout());

        vm.NewSheetCommand.Execute(null);

        Assert.Equal(0, printer.PrinterStatus?.BytesReceived);
        await vm.Printout.RefreshAsync();
        Assert.Empty(vm.Printout.Pages);
    }

    [Fact]
    public void KayproViewModel_PowerAndRuntimeControllerLifecycle_TransitionsCleanly()
    {
        using KayproEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using KayproViewModel vm = new(session, settings, loc);

        IEmulatorRuntimeController runtime = Assert.IsAssignableFrom<IEmulatorRuntimeController>(vm);
        Assert.Equal("kaypro", runtime.MachineId);
        Assert.True(runtime.IsPoweredOn);
        Assert.True(runtime.GetStatus().IsPoweredOn);

        vm.StepSingleFrameForTest();
        Assert.Contains("KAYPRO II", runtime.GetStatus().ScreenText, StringComparison.Ordinal);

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
        Assert.True(runtime.GetStatus().IsPoweredOn);
        Assert.True(runtime.Reset());

        Assert.True(runtime.SendText("DIR\r"));
        vm.CommandInputText = "STAT";
        vm.SendCommandTextCommand.Execute(null);
        Assert.Equal(string.Empty, vm.CommandInputText);

        Assert.True(runtime.Reset());
        Assert.False(runtime.SendText(new string('A', 300)));
        Assert.True(runtime.SendText(new string('A', 256))); // nothing of the refused text was queued

        Assert.False(runtime.LoadTape("unsupported.tap"));
        Assert.False(runtime.TapeControl("play"));
    }

    [Fact]
    public void KayproViewModel_AllSixContracts_WorkEndToEnd()
    {
        using KayproEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using KayproViewModel vm = new(session, settings, loc);

        // 1. IEmulatorRuntimeController
        IEmulatorRuntimeController runtime = Assert.IsAssignableFrom<IEmulatorRuntimeController>(vm);
        Assert.Equal("kaypro", runtime.MachineId);

        // 2. IEmulatorDisplayOptions (defaults to Green phosphor)
        IEmulatorDisplayOptions display = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(vm);
        Assert.Equal(MonitorPhosphorMode.Green, display.PhosphorMode);
        Assert.False(display.ShowScanlines);
        display.PhosphorMode = MonitorPhosphorMode.Amber;
        display.ShowScanlines = true;
        Assert.Equal(MonitorPhosphorMode.Amber, vm.PhosphorMode);
        Assert.True(vm.ShowScanlines);

        // 3. IEmulatorProfileSelector
        IEmulatorProfileSelector profiles = Assert.IsAssignableFrom<IEmulatorProfileSelector>(vm);
        Assert.Equal("kaypro2-builtin", profiles.SelectedProfileId);
        Assert.Equal(["kaypro2-builtin", "kaypro2-rom", "kaypro4-rom"], profiles.AvailableProfileIds);
        Assert.False(profiles.SelectProfile("missing-profile"));
        vm.StepSingleFrameForTest();
        Assert.Contains("KAYPRO II", runtime.GetStatus().ScreenText, StringComparison.Ordinal);

        // Selecting kaypro2-rom uses external 81-149C/81-146 ROM when present, or falls back cleanly to built-in ROM
        Assert.True(profiles.SelectProfile("kaypro2-rom"));
        Assert.Equal("kaypro2-rom", profiles.SelectedProfileId);
        Assert.True(session.HasValidRoms);
        vm.StepSingleFrameForTest();
        Assert.True(session.TotalCycles > 0);

        Assert.True(profiles.SelectProfile("kaypro4-rom"));
        Assert.Equal("kaypro4-rom", profiles.SelectedProfileId);
        Assert.True(settings.Current.MachineProfiles.TryGetValue("kaypro", out string? persistedId));
        Assert.Equal("kaypro4-rom", persistedId);

        using KayproEmulatorSession restoredSession = new();
        using KayproViewModel restoredVm = new(restoredSession, settings, loc);
        Assert.Equal("kaypro4-rom", restoredVm.SelectedProfileId);
        Assert.Equal("kaypro4-rom", restoredSession.SelectedProfile.Id);

        // 4. IEmulatorCaptureController
        IEmulatorCaptureController capture = Assert.IsAssignableFrom<IEmulatorCaptureController>(vm);
        Assert.False(capture.IsRecordingWav);
        Assert.False(capture.SaveScreenshotToFile(string.Empty));

        string tempDir = Path.Combine(Path.GetTempPath(), $"wpfapp4-kaypro-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string wavPath = Path.Combine(tempDir, "bell.wav");
            Assert.True(capture.StartWavRecording(wavPath));
            Assert.True(capture.IsRecordingWav);

            vm.StepSingleFrameForTest();
            short[] pcm = new short[735];
            _ = session.ReadAudioSamples(pcm);

            string? stoppedPath = capture.StopWavRecording();
            Assert.Equal(Path.GetFullPath(wavPath), stoppedPath);
            Assert.False(capture.IsRecordingWav);
            byte[] wavBytes = File.ReadAllBytes(wavPath);
            Assert.True(wavBytes.Length >= 44);
            Assert.Equal("RIFF"u8.ToArray(), wavBytes[..4]);
            Assert.Equal("WAVE"u8.ToArray(), wavBytes[8..12]);

            string pngPath = Path.Combine(tempDir, "kaypro.png");
            Assert.True(capture.SaveScreenshotToFile(pngPath));
            byte[] pngBytes = File.ReadAllBytes(pngPath);
            Assert.True(pngBytes.Length > 8);
            Assert.Equal([0x89, 0x50, 0x4E, 0x47], pngBytes[..4]);

            // 5. IEmulatorStateController
            IEmulatorStateController stateController = Assert.IsAssignableFrom<IEmulatorStateController>(vm);
            Assert.Equal(".kayprostate", stateController.StateFileExtension);
            Assert.False(stateController.HasQuickSave);
            Assert.False(stateController.QuickLoad());
            Assert.False(vm.QuickLoadCommand.CanExecute(null));

            long cyclesAtSave = session.TotalCycles;
            Assert.True(stateController.QuickSave());
            Assert.True(stateController.HasQuickSave);
            Assert.True(vm.QuickLoadCommand.CanExecute(null));

            vm.StepSingleFrameForTest();
            Assert.True(session.TotalCycles > cyclesAtSave);
            Assert.True(stateController.QuickLoad());
            Assert.Equal(cyclesAtSave, session.TotalCycles);

            string statePath = Path.Combine(tempDir, "test.kayprostate");
            Assert.True(stateController.SaveStateToFile(statePath));
            Assert.True(File.Exists(statePath));

            vm.StepSingleFrameForTest();
            Assert.True(stateController.LoadStateFromFile(statePath));
            Assert.Equal(cyclesAtSave, session.TotalCycles);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }

        // 6. IEmulatorDebuggerController
        IEmulatorDebuggerController debugger = Assert.IsAssignableFrom<IEmulatorDebuggerController>(vm);
        Assert.Equal("Zilog Z80", debugger.CpuArchitecture);
        Assert.Equal("Kaypro II/4 · Z80 Monitor", vm.Debugger.Title);
        loc.SetLanguage("pl-PL");
        Assert.Equal("Kaypro II/4 · monitor Z80", vm.Debugger.Title);
        loc.SetLanguage("en-US");
        Assert.Equal("Kaypro II/4 · Z80 Monitor", vm.Debugger.Title);
        Assert.False(debugger.IsDebuggerOpen);

        Assert.True(debugger.ToggleBreakpoint(0x0805));
        Assert.Equal([0x0805], debugger.GetBreakpoints());
        Assert.False(debugger.ToggleBreakpoint(0x0805));
        Assert.Empty(debugger.GetBreakpoints());
        debugger.ClearBreakpoints();

        IReadOnlyList<CpuRegisterSnapshot> regs = debugger.ReadRegisters();
        Assert.Contains(regs, r => r.Name == "PC");
        Assert.Contains(regs, r => r.Name == "AF");
        Assert.Equal(16, debugger.ReadMemory(0x3000, 16).Length);

        string disasm = debugger.DisassembleAt(0x0000, 4);
        Assert.Equal(4, disasm.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);

        long cyclesBeforeStep = session.TotalCycles;
        debugger.StepInstruction();
        Assert.True(session.TotalCycles > cyclesBeforeStep);

        debugger.IsDebuggerOpen = true;
        Assert.True(vm.ShowDebugger);
        vm.Debugger.Refresh();
        CpuRegisterSnapshot shownPc = debugger.ReadRegisters().Single(static r => r.Name == "PC");
        Assert.Equal(
            $"${shownPc.Value:X4}",
            vm.Debugger.Groups.SelectMany(static g => g.Cells).Single(static c => c.Name == "PC").Text);
        Assert.Contains("$3000:", vm.Debugger.MemoryHexDump, StringComparison.Ordinal);
    }

    [Fact]
    public void KayproViewModel_InsertAndEjectDisk_SupportsDriveAAndDriveB()
    {
        using KayproEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using KayproViewModel vm = new(session, settings, loc);

        IEmulatorRuntimeController runtime = Assert.IsAssignableFrom<IEmulatorRuntimeController>(vm);

        string tempDir = Path.Combine(Path.GetTempPath(), $"wpfapp4-kaypro-disk-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string diskAPath = Path.Combine(tempDir, "cpm22-a.img");
            string diskBPath = Path.Combine(tempDir, "work-b.img");
            string invalidPath = Path.Combine(tempDir, "bad.img");

            byte[] ssddImage = new byte[FloppyFormats.KayproIISsdd.ImageSize];
            Encoding.ASCII.GetBytes("CP/M 2.2").CopyTo(ssddImage, 0);
            File.WriteAllBytes(diskAPath, ssddImage);
            File.WriteAllBytes(diskBPath, ssddImage);
            File.WriteAllBytes(invalidPath, new byte[123]);

            Assert.False(runtime.InsertDisk(invalidPath, driveIndex: 0));
            Assert.False(runtime.InsertDisk(diskAPath, driveIndex: 2));
            Assert.False(runtime.EjectDisk(driveIndex: 2));

            Assert.True(runtime.InsertDisk(diskAPath, driveIndex: 0));
            Assert.True(vm.HasDiskAInserted);
            Assert.Equal("cpm22-a.img", vm.MountedDiskAName);
            Assert.Equal(Path.GetFullPath(diskAPath), runtime.GetStatus().MountedDiskPath);

            Assert.True(runtime.InsertDisk(diskBPath, driveIndex: 1));
            Assert.True(vm.HasDiskBInserted);
            Assert.Equal("work-b.img", vm.MountedDiskBName);
            Assert.True(vm.SetExpansionAttached("drive-b-write", true));
            Assert.True(vm.Expansions.Single(e => e.Id == "drive-b-write").IsAttached);
            Assert.False(vm.Expansions.Single(e => e.Id == "drive-a-write").IsAttached);
            Assert.True(vm.SetExpansionAttached("drive-b-write", false));

            Assert.True(runtime.EjectDisk(driveIndex: 0));
            Assert.False(vm.HasDiskAInserted);
            Assert.Equal(Path.GetFullPath(diskBPath), runtime.GetStatus().MountedDiskPath);

            Assert.True(runtime.EjectDisk(driveIndex: 1));
            Assert.False(vm.HasDiskBInserted);
            Assert.Null(runtime.GetStatus().MountedDiskPath);

            // Switch to Kaypro 4 profile and mount 800 KB DS/DD disk
            Assert.True(vm.SelectProfile("kaypro4-rom"));
            string disk4Path = Path.Combine(tempDir, "kaypro4-dsdd.img");
            File.WriteAllBytes(disk4Path, new byte[FloppyFormats.Kaypro4Dsdd.ImageSize]);
            Assert.True(runtime.InsertDisk(disk4Path, driveIndex: 0));
            Assert.True(vm.HasDiskAInserted);
            Assert.True(runtime.EjectDisk(driveIndex: 0));
            Assert.False(vm.HasDiskAInserted);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void KayproSaveState_JsonSerialization_RoundTripsAllMachineState()
    {
        BuiltMachine built = KayproMachine.Create(KayproProfile.Kaypro2Builtin);
        KayproBus bus = (KayproBus)built.Devices["bus"];
        CpuZ80 cpu = (CpuZ80)built.Machine.Cpu;

        // Switch to RAM bank (bit 7 = 0), write RAM, switch back to ROM+Video bank (bit 7 = 1), write Video RAM
        bus.Out(KayproBus.SystemPort, 0x00);
        bus.Write(0x0100, 0xA5);
        bus.Write(0x9000, 0x5A);
        bus.Out(KayproBus.SystemPort, KayproBus.RomBankBit);
        bus.Write(0x3000, (byte)'Z');
        bus.Write(0x3001, (byte)'8');
        bus.Write(0x3002, (byte)'0');
        bus.PioGeneral.Out(2, 0x0F); // Mode 0 output on port A
        bus.PioGeneral.Out(0, 0x42);
        bus.Sio.Out(2, 0x04);
        bus.Sio.Out(2, 0x44);

        cpu.SetRegister("AF", 0x1234);
        cpu.SetRegister("BC", 0x5678);
        cpu.SetRegister("PC", 0x0800);

        KayproSaveState original = KayproSaveState.Capture(bus, cpu, KayproProfile.Kaypro2Builtin.Id, totalCycles: 12_345);
        byte[] jsonBytes = original.Serialize();
        KayproSaveState restored = KayproSaveState.Deserialize(jsonBytes);

        Assert.Equal(KayproProfile.Kaypro2Builtin.Id, restored.ProfileId);
        Assert.Equal(12_345, restored.TotalCycles);
        Assert.True(restored.RomEnabled);
        Assert.Equal(65_536, restored.Ram.Length);
        Assert.Equal(0xA5, restored.Ram[0x0100]);
        Assert.Equal(0x5A, restored.Ram[0x9000]);
        Assert.Equal((byte)'Z', restored.VideoRam[0]);

        BuiltMachine targetBuilt = KayproMachine.Create(KayproProfile.Kaypro2Builtin);
        KayproBus targetBus = (KayproBus)targetBuilt.Devices["bus"];
        CpuZ80 targetCpu = (CpuZ80)targetBuilt.Machine.Cpu;
        restored.Restore(targetBus, targetCpu);

        Assert.True(targetBus.RomBankSelected);
        Assert.Equal((byte)'Z', targetBus.Read(0x3000));
        Assert.Equal((byte)'8', targetBus.Read(0x3001));
        Assert.Equal((byte)'0', targetBus.Read(0x3002));
        Assert.Equal(0x1234, targetCpu.GetRegister("AF"));
        Assert.Equal(0x5678, targetCpu.GetRegister("BC"));
        Assert.Equal(0x0800, targetCpu.GetRegister("PC"));
        Assert.Equal(0x42, targetBus.PioGeneral.In(0));
    }

    [Fact]
    public void RejectedStateFromOtherProfile_KeepsCurrentMachine()
    {
        using KayproEmulatorSession session = new();
        session.Reconfigure(KayproProfile.Kaypro2Builtin);
        session.StepAndPublishFrame();

        KayproSaveState state = session.CaptureSaveState();
        KayproSaveState rejected = state with
        {
            ProfileId = KayproProfile.Kaypro4Rom.Id,
            CpuSnapshot = state.CpuSnapshot with { CpuName = "x" },
        };
        long cyclesBefore = session.TotalCycles;
        Assert.True(cyclesBefore > 0);

        Assert.Throws<ArgumentException>(() => session.RestoreSaveState(rejected));

        Assert.Equal(KayproProfile.Kaypro2Builtin.Id, session.SelectedProfile.Id);
        Assert.Equal(cyclesBefore, session.TotalCycles);
        Assert.True(session.IsInitialized);
    }
}
