using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

public sealed class ZxSpectrumViewModelTests
{
    internal sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged;
        public string GetString(string key) => key switch
        {
            "Zx_TapeEmptyStatus" => CurrentCulture.Name == "pl-PL" ? "Pusta" : "Empty",
            "Zx_KempstonUnavailableReason" => CurrentCulture.Name == "pl-PL" ? "Kempston niepodłączony; set_expansion expansionId=kempston attached=true" : "Kempston interface detached; use set_expansion expansionId=kempston attached=true",
            "Zx_ExpansionInterface1RomUnavailable" => CurrentCulture.Name == "pl-PL" ? "Brak ROM-u if1-2.rom w roms/zxspectrum" : "ROM if1-2.rom missing in roms/zxspectrum",
            _ => key
        };
        public string Format(string key, params object[] args) => key switch
        {
            "Debugger_Z80TitleFormat" => CurrentCulture.Name == "pl-PL" ? $"{args[0]} · monitor Z80" : $"{args[0]} · Z80 Monitor",
            "Zx_TapePlayingStatusFormat" => CurrentCulture.Name == "pl-PL" ? $"Odtwarzanie • {args[0]}%" : $"Playing • {args[0]}%",
            "Zx_TapeStoppedStatusFormat" => CurrentCulture.Name == "pl-PL" ? $"Zatrzymana • {args[0]}%" : $"Stopped • {args[0]}%",
            _ => $"{key}:{string.Join(",", args)}"
        };
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName)
        {
            CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            LanguageChanged?.Invoke(this, CurrentCulture);
        }
    }

    internal sealed class StubUserSettingsService : IUserSettingsService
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

    [Fact]
    public void ZxSpectrumViewModel_LocalizesDebuggerTitleAndTapeStatusWhenLanguageChanges()
    {
        using ZxSpectrumEmulatorSession session = new();
        StubLocalizationService localization = new();
        using ZxSpectrumViewModel vm = new(session, new StubUserSettingsService(), localization);

        Assert.Equal("ZX Spectrum · Z80 Monitor", vm.Debugger.Title);
        Assert.Equal("Empty", vm.TapeStatus);

        localization.SetLanguage("pl-PL");

        Assert.Equal("ZX Spectrum · monitor Z80", vm.Debugger.Title);
        Assert.Equal("Pusta", vm.TapeStatus);

        localization.SetLanguage("en-US");
        Assert.Equal("ZX Spectrum · Z80 Monitor", vm.Debugger.Title);
        Assert.Equal("Empty", vm.TapeStatus);
    }

    [Fact]
    public void ZxSpectrumViewModel_LocalizesPlayingAndStoppedTapeStatuses()
    {
        using ZxSpectrumEmulatorSession session = new();
        StubLocalizationService localization = new();
        using ZxSpectrumViewModel vm = new(session, new StubUserSettingsService(), localization);
        Assert.True(session.LoadTapeBytes("synthetic.tap", CreateSyntheticTap()));

        Assert.True(session.TapePlay());
        localization.SetLanguage("pl-PL");
        Assert.StartsWith("Odtwarzanie • ", vm.TapeStatus, StringComparison.Ordinal);

        Assert.True(session.TapeStop());
        localization.SetLanguage("en-US");
        Assert.StartsWith("Stopped • ", vm.TapeStatus, StringComparison.Ordinal);
    }

    [Fact]
    public void ZxSpectrumFileDialogFilters_PreserveExpectedExtensionsAndMasks()
    {
        string resourcesPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../src/WpfApp4/Resources/Strings.resx"));
        XDocument resources = XDocument.Load(resourcesPath);
        Dictionary<string, string> values = resources.Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);

        Assert.Contains("*.tap;*.tzx", values["Zx_TapeFileFilter"], StringComparison.Ordinal);
        Assert.Contains("*.trd", values["Zx_TrDosDiskFileFilter"], StringComparison.Ordinal);
        Assert.Contains("*.dsk", values["Zx_Plus3DiskFileFilter"], StringComparison.Ordinal);
        Assert.Contains("*.zxstate;*.sna;*.z80", values["Zx_LoadStateFileFilter"], StringComparison.Ordinal);
        Assert.Contains("*.png", values["Zx_ScreenshotFileFilter"], StringComparison.Ordinal);
        Assert.Contains("*.wav", values["Zx_WavFileFilter"], StringComparison.Ordinal);
        Assert.Contains("*.mdr", values["Zx_MicrodriveOpenFileFilter"], StringComparison.Ordinal);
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
    public void ZxSpectrumModule_RegistersServicesNavigationAndCommands()
    {
        ZxSpectrumModule module = new();
        Assert.Equal("zxspectrum", module.Id);
        Assert.Equal("ZX Spectrum", module.Name);
        Assert.Equal(60, module.Order);

        IReadOnlyList<ModuleNavigationDescriptor> nav = module.GetNavigationItems();
        Assert.Single(nav);
        Assert.Equal("Nav_ZxSpectrum", nav[0].LabelKey);
        Assert.Equal("\uE7F4", nav[0].Glyph);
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
    [InlineData("zx16")]
    [InlineData("zx48")]
    [InlineData("zx128")]
    [InlineData("zxplus2")]
    [InlineData("zxplus2a")]
    [InlineData("zxplus3")]
    [InlineData("zxplus")]
    [InlineData("pentagon128")]
    [InlineData("tc2048")]
    [InlineData("ts2068")]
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

    [ZxModelFact]
    public void ZxSpectrumEmulatorSession_LoadsAndControlsTapeLifecycle()
    {
        ZxSpectrumEmulatorSession session = new();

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

    private static ZxBus CreateBus()
    {
        ZxSpectrumModel model = ZxSpectrumModel.FindById("zx48")!;
        ZxUla ula = new(model.FrameTStates);
        return new ZxBus(model, new ZxMemory(model, new byte[16_384]), ula, new ZxKeyboard(ula), new ZxTapeDeck());
    }

    [Theory]
    [InlineData(0x001F)]
    [InlineData(0xFF1F)]
    [InlineData(0x00DF)] // only A5 is decoded
    [InlineData(0x00DE)] // even port: the joystick wins over the ULA
    public void Kempston_RespondsToAnyPortWithA5Low_ActiveHigh(int port)
    {
        ZxBus bus = CreateBus();
        Assert.True(bus.IsKempstonAttached);
        Assert.Equal(0x00, bus.In((ushort)port));

        bus.SetJoystick(1, JoystickButtons.Up | JoystickButtons.Fire);

        Assert.Equal(0x18, bus.In((ushort)port));
    }

    [Fact]
    public void Kempston_DoesNotAnswerKeyboardPortsWithA5High()
    {
        ZxBus bus = CreateBus();
        byte idle = bus.In(0xFEFE);

        bus.SetJoystick(1, JoystickButtons.Fire);

        Assert.Equal(idle, bus.In(0xFEFE));
    }

    [Theory]
    [InlineData(JoystickButtons.Right, 1)]
    [InlineData(JoystickButtons.Left, 2)]
    [InlineData(JoystickButtons.Down, 4)]
    [InlineData(JoystickButtons.Up, 8)]
    [InlineData(JoystickButtons.Fire, 16)]
    [InlineData(JoystickButtons.Up | JoystickButtons.Right, 9)]
    // A real stick has eight positions: opposite contacts cannot close together.
    [InlineData(JoystickButtons.Up | JoystickButtons.Down | JoystickButtons.Right, 1)]
    [InlineData(JoystickButtons.Left | JoystickButtons.Right | JoystickButtons.Up | JoystickButtons.Fire, 24)]
    public void Kempston_ReturnsTheValuesFromTheManual(JoystickButtons buttons, int expected)
    {
        ZxBus bus = CreateBus();

        bus.SetJoystick(1, buttons);

        Assert.Equal((byte)expected, bus.In(0x001F));
    }

    [Fact]
    public void Kempston_Detached_PortReadsIdleBus()
    {
        ZxBus bus = CreateBus();
        bus.SetJoystick(1, JoystickButtons.Fire);

        bus.IsKempstonAttached = false;

        Assert.Equal(0xFF, bus.In(0x001F));
    }

    [Fact]
    public void ZxSpectrumViewModel_DetachingKempston_PowerCyclesAndPersists()
    {
        using ZxSpectrumEmulatorSession session = new();
        StubUserSettingsService settings = new();
        using ZxSpectrumViewModel vm = new(session, settings, new StubLocalizationService());
        _ = Assert.IsAssignableFrom<IEmulatorExpansionController>(vm);
        EmulatorExpansion plug = Assert.Single(vm.Expansions, e => e.Id == "kempston");
        Assert.Equal(("Kempston", true, true), (plug.Name, plug.IsAvailable, plug.IsAttached));
        Assert.Null(vm.JoystickUnavailableReason);
        bool initialized = session.EnsureInitialized();
        if (initialized)
        {
            _ = session.StepAndPublishFrame();
            Assert.True(session.TotalCycles > 0);
        }

        Assert.True(vm.SetExpansionAttached("kempston", false));
        Assert.Contains("set_expansion", vm.JoystickUnavailableReason, StringComparison.Ordinal);
        Assert.False(vm.SetExpansionAttached("printer", true));

        Assert.False(session.IsKempstonAttached);
        Assert.Equal(0, session.TotalCycles);
        Assert.False(vm.SetJoystick(1, false, false, false, false, true));

        using ZxSpectrumEmulatorSession restoredSession = new();
        using ZxSpectrumViewModel restored = new(restoredSession, settings, new StubLocalizationService());
        Assert.False(restored.IsKempstonAttached);
        Assert.False(restoredSession.IsKempstonAttached);
    }

    private static void WriteAy(ZxBus bus, byte register, byte value)
    {
        bus.Out(0xFFFD, register);
        bus.Out(0xBFFD, value);
    }

    [Fact]
    public void Melodik_IsDetachedByDefault_AndAyPortsAreIdle()
    {
        ZxBus bus = CreateBus();

        WriteAy(bus, 8, 15);

        Assert.True(bus.SupportsMelodik);
        Assert.False(bus.IsMelodikAttached);
        Assert.Null(bus.Ay);
        Assert.Equal(0xFF, bus.In(0xFFFD));
    }

    [Fact]
    public void Melodik_Attached_AnswersOn128kPortsAt175MHz()
    {
        ZxBus bus = CreateBus();

        bus.IsMelodikAttached = true;
        WriteAy(bus, 0, 0x5A);

        Assert.NotNull(bus.Ay);
        Assert.Equal(1_750_000, bus.Model.ClockHz / 2);
        bus.Out(0xFFFD, 0);
        Assert.Equal(0x5A, bus.In(0xFFFD));

        bus.IsMelodikAttached = false;
        Assert.Null(bus.Ay);
        Assert.Equal(0xFF, bus.In(0xFFFD));
    }

    [Fact]
    public void Melodik_CannotBeAddedToAModelWithBuiltInAy()
    {
        ZxSpectrumModel model = ZxSpectrumModel.FindById("zx128")!;
        ZxUla ula = new(model.FrameTStates);
        ZxBus bus = new(model, new ZxMemory(model, new byte[model.RomSizeBytes]), ula, new ZxKeyboard(ula), new ZxTapeDeck());
        var builtIn = bus.Ay;

        bus.IsMelodikAttached = true;

        Assert.False(bus.SupportsMelodik);
        Assert.False(bus.IsMelodikAttached);
        Assert.Same(builtIn, bus.Ay);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Melodik_Z80ProgramOnA48K_IsAudibleOnlyWhenAttached(bool attached)
    {
        // LD HL,table / loop: LD BC,$FFFD; LD A,(HL); CP $FF; JR Z,halt; OUT (C),A; INC HL;
        // LD B,$BF; LD A,(HL); OUT (C),A; INC HL; JR loop / halt: JR halt
        byte[] rom = new byte[16_384];
        byte[] program =
        [
            0x21, 0x18, 0x00,
            0x01, 0xFD, 0xFF, 0x7E, 0xFE, 0xFF, 0x28, 0x0B, 0xED, 0x79, 0x23,
            0x06, 0xBF, 0x7E, 0xED, 0x79, 0x23, 0x18, 0xED,
            0x18, 0xFE
        ];
        program.CopyTo(rom, 0);
        // table at $0018: tone A period $0100, mixer = tone A only, volume A = 15, terminator.
        new byte[] { 0, 0x00, 1, 0x01, 7, 0x3E, 8, 0x0F, 0xFF }.CopyTo(rom, 0x18);

        var built = ZxMachine.Create(ZxSpectrumModel.FindById("zx48")!, rom);
        ZxBus bus = (ZxBus)built.Devices["bus"];
        bus.IsMelodikAttached = attached;

        _ = built.Machine.Run(350_000, CancellationToken.None);
        short[] samples = new short[4096];
        int count = bus.ReadSamples(samples);

        Assert.True(count > 1000);
        int peakToPeak = samples.Take(count).Max() - samples.Take(count).Min();
        Assert.Equal(attached, peakToPeak > 1000);
    }

    [Fact]
    public void ZxSpectrumViewModel_AttachingMelodik_PowerCyclesAndPersists_OnlyOn48K()
    {
        using ZxSpectrumEmulatorSession session = new();
        StubUserSettingsService settings = new();
        using ZxSpectrumViewModel vm = new(session, settings, new StubLocalizationService());
        Assert.True(vm.SelectProfile("zx48"));
        IEmulatorExpansionController expansions = Assert.IsAssignableFrom<IEmulatorExpansionController>(vm);
        EmulatorExpansion melodik = Assert.Single(expansions.Expansions, e => e.Id == "melodik");
        Assert.Equal(("Melodik", true, false), (melodik.Name, melodik.IsAvailable, melodik.IsAttached));
        Assert.Null(melodik.UnavailableReason);
        if (session.EnsureInitialized())
        {
            _ = session.StepAndPublishFrame();
        }

        Assert.True(expansions.SetExpansionAttached("melodik", true));

        Assert.True(session.IsMelodikAttached);
        Assert.Equal(0, session.TotalCycles);

        using ZxSpectrumEmulatorSession restoredSession = new();
        using ZxSpectrumViewModel restored = new(restoredSession, settings, new StubLocalizationService());
        Assert.True(restored.IsMelodikAttached);

        Assert.True(restored.SelectProfile("zx128"));
        EmulatorExpansion on128 = Assert.Single(restored.Expansions, e => e.Id == "melodik");
        Assert.False(on128.IsAvailable);
        Assert.False(on128.IsAttached);
        Assert.NotNull(on128.UnavailableReason);
        Assert.False(restored.CanAttachMelodik);
        Assert.False(restored.SetExpansionAttached("melodik", false));
    }

    private static EmulatorExpansion Expansion(ZxSpectrumViewModel vm, string id) => Assert.Single(vm.Expansions, e => e.Id == id);

    /// <summary>A session whose ROMs are synthetic, so the test does not depend on local ROM dumps.</summary>
    private static ZxSpectrumEmulatorSession SessionWithInterfaceRom()
    {
        ZxSpectrumEmulatorSession session = new();
        session.SetInterface1Rom(new byte[ZxInterface1.RomLength]);
        return session;
    }

    private static string WriteCartridge(string directory, int sectors = 10)
    {
        string path = Path.Combine(directory, "tape.mdr");
        File.WriteAllBytes(path, new byte[sectors * ZxMdrCartridge.SectorLength]);
        return path;
    }

    [Fact]
    public void Interface1_IsAvailableOn16K48KAnd128KOnly_AndNeedsItsRom()
    {
        using ZxSpectrumEmulatorSession session = SessionWithInterfaceRom();
        using ZxSpectrumViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        Assert.True(vm.SelectProfile("zx48"));
        Assert.Equal(("ZX Interface 1", true, false), (Expansion(vm, "interface1").Name, Expansion(vm, "interface1").IsAvailable, Expansion(vm, "interface1").IsAttached));
        foreach (string model in new[] { "zx16", "zxplus", "zx128" })
        {
            Assert.True(vm.SelectProfile(model));
            Assert.True(Expansion(vm, "interface1").IsAvailable);
        }

        foreach (string model in new[] { "zxplus2", "zxplus2a", "zxplus3", "pentagon128", "tc2048", "ts2068" })
        {
            Assert.True(vm.SelectProfile(model));
            Assert.False(Expansion(vm, "interface1").IsAvailable);
            Assert.False(vm.SetExpansionAttached("interface1", true));
        }

        using ZxSpectrumEmulatorSession withoutRom = new();
        withoutRom.SetInterface1Rom(null);
        using ZxSpectrumViewModel bare = new(withoutRom, new StubUserSettingsService(), new StubLocalizationService());
        Assert.True(bare.SelectProfile("zx48"));
        Assert.False(Expansion(bare, "interface1").IsAvailable);
        Assert.Contains("ROM", Expansion(bare, "interface1").UnavailableReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Interface1_AttachPowerCycles_Persists_AndKeepsTheCartridgeAcrossModelsAndUnplugging()
    {
        string directory = Directory.CreateTempSubdirectory("wpfapp4-mdr-").FullName;
        try
        {
            using ZxSpectrumEmulatorSession session = SessionWithInterfaceRom();
            StubUserSettingsService settings = new();
            using ZxSpectrumViewModel vm = new(session, settings, new StubLocalizationService());
            Assert.True(vm.SelectProfile("zx48"));
            _ = Assert.IsAssignableFrom<IEmulatorMicrodriveController>(vm);
            Assert.Empty(vm.Microdrives);
            Assert.False(vm.InsertMicrodriveCartridge(0, WriteCartridge(directory)));

            Assert.True(vm.SetExpansionAttached("interface1", true));
            Assert.Equal(0, session.TotalCycles);
            Assert.True(vm.InsertMicrodriveCartridge(0, WriteCartridge(directory, sectors: 12)));

            EmulatorMicrodrive drive = Assert.Single(vm.Microdrives);
            Assert.Equal((0, "tape.mdr", 12, false, false, false), (drive.Index, drive.CartridgeName, drive.SectorCount, drive.IsMotorOn, drive.IsWriteProtected, drive.HasUnsavedChanges));
            Assert.Equal("tape.mdr", vm.MicrodriveCartridgeName);

            Assert.True(vm.SelectProfile("zx128"));
            Assert.Equal("tape.mdr", Assert.Single(vm.Microdrives).CartridgeName);
            Assert.True(vm.SetExpansionAttached("interface1", false));
            Assert.True(vm.SetExpansionAttached("interface1", true));
            Assert.Equal("tape.mdr", Assert.Single(vm.Microdrives).CartridgeName);

            using ZxSpectrumEmulatorSession restoredSession = SessionWithInterfaceRom();
            using ZxSpectrumViewModel restored = new(restoredSession, settings, new StubLocalizationService());
            Assert.True(Expansion(restored, "interface1").IsAttached);

            Assert.True(vm.EjectMicrodriveCartridge(0));
            Assert.Null(Assert.Single(vm.Microdrives).CartridgeName);
            Assert.False(vm.EjectMicrodriveCartridge(0));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Microdrive_BadImageOrDrive_IsRefusedWithAReason_AndKeepsTheOldCartridge()
    {
        string directory = Directory.CreateTempSubdirectory("wpfapp4-mdr-").FullName;
        try
        {
            using ZxSpectrumEmulatorSession session = SessionWithInterfaceRom();
            using ZxSpectrumViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
            Assert.True(vm.SelectProfile("zx48"));
            Assert.True(vm.SetExpansionAttached("interface1", true));
            string good = WriteCartridge(directory);
            Assert.True(vm.InsertMicrodriveCartridge(0, good));
            string bad = Path.Combine(directory, "bad.mdr");
            File.WriteAllBytes(bad, new byte[100]);
            byte[] before = File.ReadAllBytes(good);

            Assert.False(vm.InsertMicrodriveCartridge(0, bad));
            Assert.StartsWith("Zx_ErrorBadMdr:", vm.MicrodriveError, StringComparison.Ordinal);
            Assert.False(vm.InsertMicrodriveCartridge(1, good));
            Assert.False(vm.InsertMicrodriveCartridge(0, Path.Combine(directory, "missing.mdr")));
            Assert.Equal("tape.mdr", Assert.Single(vm.Microdrives).CartridgeName);
            Assert.Equal(before, File.ReadAllBytes(good));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [ZxModelFact]
    public void SaveState_RestoresPagedInterfaceRom_LegacySnapshotRefusesIt()
    {
        using ZxSpectrumEmulatorSession session = SessionWithInterfaceRom();
        using ZxSpectrumViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        Assert.True(vm.SelectProfile("zx48"));
        Assert.True(vm.SetExpansionAttached("interface1", true));
        Assert.True(session.EnsureInitialized());

        IEmulatorStateController states = vm;
        Assert.True(states.QuickSave());
        session.Interface1!.BeforeOpcodeFetch(0x0008);

        Assert.True(states.QuickSave());
        Assert.Equal("Zx_ErrorStateIf1Paged", Assert.Throws<ZxException>(() => session.SaveStateToBytes("legacy.sna")).Error.Key);
        session.Interface1!.AfterOpcodeFetch(0x0700);
        Assert.False(session.Interface1!.IsRomPaged);

        Assert.True(states.QuickLoad());
        Assert.True(session.Interface1!.IsRomPaged);
    }

    /// <summary>What the emulated machine does when it writes: change the tape of the inserted cartridge.</summary>
    private static void SimulateWrite(ZxSpectrumEmulatorSession session, byte value)
    {
        ZxInterface1 interface1 = session.Interface1!;
        ZxBus bus = new(ZxSpectrumModel.FindById("zx48")!, new ZxMemory(ZxSpectrumModel.FindById("zx48")!, new byte[16_384]),
            new ZxUla(69_888), new ZxKeyboard(new ZxUla(69_888)), new ZxTapeDeck());
        ZxMdrCartridge cartridge = interface1.GetCartridge(0)!;
        ZxInterface1 writer = new(new byte[ZxInterface1.RomLength]);
        writer.Insert(0, cartridge);
        bus.Interface1 = writer;
        for (int drive = 8; drive >= 1; drive--)
        {
            byte data = (byte)(drive == 1 ? 0 : 1);
            bus.Out(0xEF, (byte)(0xEE | data));
            bus.Out(0xEF, (byte)(0xEC | data));
        }

        _ = bus.In(0xEF);
        for (int i = 0; i < 10; i++) bus.Out(0xE7, 0x00);
        bus.Out(0xE7, 0xFF);
        bus.Out(0xE7, 0xFF);
        for (int i = 0; i < 15; i++) bus.Out(0xE7, value);
    }

    private static void WithDrive(Action<ZxSpectrumEmulatorSession, ZxSpectrumViewModel, string> test)
    {
        string directory = Directory.CreateTempSubdirectory("wpfapp4-mdr-").FullName;
        try
        {
            using ZxSpectrumEmulatorSession session = SessionWithInterfaceRom();
            using ZxSpectrumViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
            Assert.True(vm.SelectProfile("zx48"));
            Assert.True(vm.SetExpansionAttached("interface1", true));
            test(session, vm, directory);
        }
        finally
        {
            foreach (string file in Directory.GetFiles(directory)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Microdrive_NativeStateRestoresCartridgeWithoutOverwritingNewerFile() => WithDrive((session, vm, directory) =>
    {
        string path = WriteCartridge(directory);
        Assert.True(vm.InsertMicrodriveCartridge(0, path));
        SimulateWrite(session, 0x42);
        byte[] snapshot = session.CaptureSaveState().Serialize();
        SimulateWrite(session, 0x99);
        Assert.True(vm.SaveMicrodriveCartridge(0));
        Assert.Equal(0x99, File.ReadAllBytes(path)[0]);

        session.RestoreSaveState(ZxSaveState.Deserialize(snapshot));
        Assert.True(vm.SaveMicrodriveCartridge(0));
        Assert.Equal(0x99, File.ReadAllBytes(path)[0]);
        string recovery = Assert.Single(Directory.GetFiles(directory, "*.conflict-*.mdr"));
        Assert.Equal(0x42, File.ReadAllBytes(recovery)[0]);
    });

    [Fact]
    public void Microdrive_New_CreatesABlankFile_AndNeverOverwritesOne() => WithDrive((_, vm, directory) =>
    {
        string path = Path.Combine(directory, "new.mdr");

        Assert.True(vm.CreateMicrodriveCartridge(0, path));

        Assert.Equal((ZxMdrCartridge.DefaultSectors * ZxMdrCartridge.SectorLength) + 1, new FileInfo(path).Length);
        EmulatorMicrodrive drive = Assert.Single(vm.Microdrives);
        Assert.Equal(("new.mdr", ZxMdrCartridge.DefaultSectors, false, false), (drive.CartridgeName, drive.SectorCount, drive.IsWriteProtected, drive.HasUnsavedChanges));

        File.WriteAllText(Path.Combine(directory, "keep.mdr"), "precious");
        Assert.False(vm.CreateMicrodriveCartridge(0, Path.Combine(directory, "keep.mdr")));
        Assert.Equal("Zx_ErrorMdrExists:keep.mdr", vm.MicrodriveError);
        Assert.Equal("precious", File.ReadAllText(Path.Combine(directory, "keep.mdr")));
        Assert.Equal("new.mdr", Assert.Single(vm.Microdrives).CartridgeName);
    });

    [Theory]
    [InlineData("save")]
    [InlineData("eject")]
    [InlineData("unplug")]
    [InlineData("poweroff")]
    [InlineData("model")]
    [InlineData("insert")]
    [InlineData("dispose")]
    public void Microdrive_Writes_ReachTheFile(string trigger) => WithDrive((session, vm, directory) =>
    {
        string path = WriteCartridge(directory);
        Assert.True(vm.InsertMicrodriveCartridge(0, path));
        SimulateWrite(session, 0x42);
        Assert.True(Assert.Single(vm.Microdrives).HasUnsavedChanges);
        Assert.NotEqual(0x42, File.ReadAllBytes(path)[0]); // not written behind the user's back yet

        switch (trigger)
        {
            case "save": Assert.True(vm.SaveMicrodriveCartridge(0)); break;
            case "eject": Assert.True(vm.EjectMicrodriveCartridge(0)); break;
            case "unplug": Assert.True(vm.SetExpansionAttached("interface1", false)); break;
            case "poweroff": Assert.True(vm.PowerOff()); break;
            case "model": Assert.True(vm.SelectProfile("zxplus3")); break;
            case "insert":
                string other = Path.Combine(directory, "other.mdr");
                File.WriteAllBytes(other, new byte[10 * ZxMdrCartridge.SectorLength]);
                Assert.True(vm.InsertMicrodriveCartridge(0, other));
                break;
            default: session.Dispose(); break;
        }

        Assert.Equal(0x42, File.ReadAllBytes(path)[0]);
        Assert.Empty(Directory.GetFiles(directory, "*.tmp*"));
    });

    [Fact]
    public void Microdrive_FailedSave_KeepsTheCartridgeAndTheOldFile() => WithDrive((session, vm, directory) =>
    {
        string path = WriteCartridge(directory);
        Assert.True(vm.InsertMicrodriveCartridge(0, path));
        SimulateWrite(session, 0x42);
        byte[] original = File.ReadAllBytes(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) // blocks replacing the file
        {
            Assert.False(vm.EjectMicrodriveCartridge(0));
            Assert.False(string.IsNullOrWhiteSpace(vm.MicrodriveError));
            Assert.False(vm.SaveMicrodriveCartridge(0));
            Assert.False(vm.InsertMicrodriveCartridge(0, path));
        }

        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.True(Assert.Single(vm.Microdrives).HasUnsavedChanges);
        Assert.Empty(Directory.GetFiles(directory, "*.tmp*"));

        Assert.True(vm.EjectMicrodriveCartridge(0));
        Assert.Equal(0x42, File.ReadAllBytes(path)[0]);
    });

    [Fact]
    public void Microdrive_ReadOnlyFile_IsWriteProtected_AndCannotBeUnprotected() => WithDrive((session, vm, directory) =>
    {
        string path = WriteCartridge(directory);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        byte[] original = File.ReadAllBytes(path);

        Assert.True(vm.InsertMicrodriveCartridge(0, path));

        Assert.True(Assert.Single(vm.Microdrives).IsWriteProtected);
        SimulateWrite(session, 0x42);
        Assert.False(Assert.Single(vm.Microdrives).HasUnsavedChanges);
        Assert.False(vm.SetMicrodriveWriteProtection(0, false));
        Assert.True(vm.EjectMicrodriveCartridge(0));
        Assert.Equal(original, File.ReadAllBytes(path));
    });

    [Fact]
    public void Microdrive_WriteProtection_IsStoredInTheImage() => WithDrive((_, vm, directory) =>
    {
        string path = Path.Combine(directory, "tab.mdr");
        Assert.True(vm.CreateMicrodriveCartridge(0, path));

        Assert.True(vm.SetMicrodriveWriteProtection(0, true));
        Assert.True(vm.IsMicrodriveWriteProtected);
        Assert.True(vm.EjectMicrodriveCartridge(0));

        Assert.True(ZxMdrCartridge.Parse(File.ReadAllBytes(path)).IsWriteProtected);
    });

    [Fact]
    public void Microdrive_ACartridgeIsInOneDriveAtATime_AlsoAcrossMachines() => WithDrive((_, vm, directory) =>
    {
        ZxSpectrumEmulatorSession otherSession = SessionWithInterfaceRom();
        using ZxSpectrumViewModel other = new(otherSession, new StubUserSettingsService(), new StubLocalizationService());
        Assert.True(other.SelectProfile("zx48"));
        Assert.True(other.SetExpansionAttached("interface1", true));
        string path = WriteCartridge(directory);
        Assert.True(vm.InsertMicrodriveCartridge(0, path));

        Assert.False(other.InsertMicrodriveCartridge(0, path));
        Assert.StartsWith("Zx_ErrorMdrInUse", other.MicrodriveError, StringComparison.Ordinal);
        Assert.False(other.InsertMicrodriveCartridge(0, path.ToUpperInvariant()));
        Assert.False(vm.InsertMicrodriveCartridge(1, path)); // nor in a second drive of the same machine

        // Unplugging the interface keeps the cartridge in its drive.
        Assert.True(vm.SetExpansionAttached("interface1", false));
        Assert.False(other.InsertMicrodriveCartridge(0, path));
        Assert.True(vm.SetExpansionAttached("interface1", true));

        Assert.True(vm.EjectMicrodriveCartridge(0));
        Assert.True(other.InsertMicrodriveCartridge(0, path));
        Assert.False(vm.InsertMicrodriveCartridge(0, path));

        // A machine that is gone, as when its tile is removed, holds nothing.
        otherSession.Dispose();
        Assert.True(vm.InsertMicrodriveCartridge(0, path));

        // A new cartridge cannot take the place of a held one whose file was deleted meanwhile.
        File.Delete(path);
        Assert.False(vm.CreateMicrodriveCartridge(1, path));
        Assert.False(File.Exists(path));
    });

    [Fact]
    public void Microdrive_FileChangedOutside_IsNotOverwritten() => WithDrive((session, vm, directory) =>
    {
        string path = WriteCartridge(directory);
        Assert.True(vm.InsertMicrodriveCartridge(0, path));
        byte[] outside = File.ReadAllBytes(path);
        outside[(5 * ZxMdrCartridge.SectorLength) + 100] = 0x99;
        File.WriteAllBytes(path, outside);
        SimulateWrite(session, 0x42);

        Assert.True(vm.SaveMicrodriveCartridge(0));

        Assert.Equal(outside, File.ReadAllBytes(path));
        string copy = Assert.Single(Directory.GetFiles(directory, "*.conflict-*.mdr"));
        Assert.Equal(0x42, File.ReadAllBytes(copy)[0]);
        Assert.Equal(Path.GetFileName(copy), Assert.Single(vm.Microdrives).CartridgeName);
    });

    [Fact]
    public void Microdrive_InsertingTheSameFileAgain_KeepsWhatWasWritten() => WithDrive((session, vm, directory) =>
    {
        string path = WriteCartridge(directory);
        Assert.True(vm.InsertMicrodriveCartridge(0, path));
        SimulateWrite(session, 0x42);

        Assert.True(vm.InsertMicrodriveCartridge(0, path));

        Assert.Equal(0x42, session.Interface1!.GetCartridge(0)!.ToImage()[0]);
        Assert.Equal(0x42, File.ReadAllBytes(path)[0]);
    });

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
    public void ZxControllerViewModel_TimexModel_MapsMultipleSlotsToPort1AndPort2Simultaneously()
    {
        ZxSpectrumEmulatorSession session = new();
        StubUserSettingsService settings = new();
        settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["zxspectrum"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });

        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadLeft, 0, 0, 0, 0, 0, 0);

        using ZxSpectrumViewModel vm = new(session, settings, new StubLocalizationService(), gamepad);
        Assert.Equal([1], vm.Controller.AvailablePorts);

        Assert.True(vm.SelectProfile(ZxSpectrumModel.TimexTs2068.Id));
        Assert.Equal([1, 2], vm.Controller.AvailablePorts);

        bool initialized = session.EnsureInitialized();
        vm.Controller.PollAndApply();

        Assert.True(vm.Controller.IsGamepadConnected);
        Assert.True(vm.Controller.UpActive);
        Assert.True(vm.Controller.FireActive);
        if (initialized)
        {
            Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystick(1));
            Assert.Equal(JoystickButtons.Left, session.GetJoystick(2));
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
        Assert.Equal(10, ZxSpectrumEmulatorSession.AvailableModels.Count);
        Assert.Equal("zx48", ZxSpectrumEmulatorSession.AvailableModels[0].Id); // the default model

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

#pragma warning disable CA1859 // Intentionally testing interface contracts via interface-typed locals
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
#pragma warning restore CA1859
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

    [Fact]
    public void ZxSpectrumViewModel_StateController_QuickSaveQuickLoadAndFileRoundTrip()
    {
        ZxSpectrumEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using ZxSpectrumViewModel vm = new(session, settings, loc);

        IEmulatorStateController stateController = vm;
        Assert.Equal(".zxstate", stateController.StateFileExtension);
        Assert.False(stateController.HasQuickSave);
        Assert.False(stateController.QuickLoad());
        Assert.False(vm.QuickLoadCommand.CanExecute(null));

        if (!session.HasValidRoms)
        {
            return;
        }

        vm.StepSingleFrameForTest();
        for (int i = 0; i < 10; i++)
        {
            vm.StepSingleFrameForTest();
        }

        long cyclesAtSave = session.TotalCycles;
        Assert.True(stateController.QuickSave());
        Assert.True(stateController.HasQuickSave);
        Assert.True(vm.QuickLoadCommand.CanExecute(null));

        for (int i = 0; i < 5; i++)
        {
            vm.StepSingleFrameForTest();
        }

        Assert.True(session.TotalCycles > cyclesAtSave);
        Assert.True(stateController.QuickLoad());
        Assert.Equal(cyclesAtSave, session.TotalCycles);

        string tempDir = Path.Combine(Path.GetTempPath(), $"wpfapp4-zx-state-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string zxStatePath = Path.Combine(tempDir, "test.zxstate");
            Assert.True(stateController.SaveStateToFile(zxStatePath));
            Assert.True(File.Exists(zxStatePath));

            for (int i = 0; i < 5; i++)
            {
                vm.StepSingleFrameForTest();
            }

            Assert.True(stateController.LoadStateFromFile(zxStatePath));
            Assert.Equal(cyclesAtSave, session.TotalCycles);

            string snaPath = Path.Combine(tempDir, "test48.sna");
            byte[] snaBytes = CreateSyntheticSna48(pc: 0x8000, border: 2);
            File.WriteAllBytes(snaPath, snaBytes);
            Assert.True(stateController.LoadStateFromFile(snaPath));
            Assert.Equal(ZxSpectrumModel.Spectrum48, vm.SelectedModel);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ZxSaveState_NativeSnaAndZ80Snapshots_RoundTripAndRestoreState()
    {
        // 48K native .zxstate + .sna + .z80 v1
        BuiltMachine built48 = ZxMachine.Create(ZxSpectrumModel.Spectrum48, new byte[ZxSpectrumModel.Spectrum48.RomSizeBytes]);
        ZxBus bus48 = (ZxBus)built48.Devices["bus"];
        CpuZ80 cpu48 = (CpuZ80)built48.Machine.Cpu;

        bus48.Write(0x4000, 0xAA);
        bus48.Write(0x8123, 0x55);
        bus48.Write(0xFF00, 0x77);
        bus48.Out(0xFE, 0x05);
        cpu48.SetRegister("AF", 0x1234);
        cpu48.SetRegister("BC", 0x5678);
        cpu48.SetRegister("PC", 0x9000);
        cpu48.SetRegister("SP", 0xFF80);
        cpu48.SetRegister("IM", 1);

        byte[] serialized = ZxSaveState.Capture(bus48, cpu48, 12345).Serialize();
        ZxSaveState restored = ZxSaveState.Deserialize(serialized);

        bus48.Reset();
        cpu48.Reset();
        Assert.Equal(0, bus48.Read(0x8123));

        restored.Restore(bus48, cpu48);
        Assert.Equal(0xAA, bus48.Read(0x4000));
        Assert.Equal(0x55, bus48.Read(0x8123));
        Assert.Equal(0x77, bus48.Read(0xFF00));
        Assert.Equal(5, bus48.Ula.BorderColor);
        Assert.Equal(0x1234, cpu48.GetRegister("AF"));
        Assert.Equal(0x5678, cpu48.GetRegister("BC"));
        Assert.Equal(0x9000, cpu48.GetRegister("PC"));

        // 48K .sna round-trip
        byte[] sna48 = ZxSaveState.SaveSna(bus48, cpu48);
        Assert.Equal(ZxSaveState.Sna48Size, sna48.Length);
        bus48.Reset();
        ZxSaveState.LoadSna(sna48, bus48, cpu48);
        Assert.Equal(0xAA, bus48.Read(0x4000));
        Assert.Equal(0x55, bus48.Read(0x8123));
        Assert.Equal(0x1234, cpu48.GetRegister("AF"));
        Assert.Equal(0x9000, cpu48.GetRegister("PC"));
        Assert.Equal(0xFF80, cpu48.GetRegister("SP"));
        Assert.Equal(5, bus48.Ula.BorderColor);

        // 48K .z80 v1 compressed load
        byte[] z80V1 = CreateSyntheticZ80V1Compressed(pc: 0x8200, border: 3, fillByte: 0xC3);
        ZxSaveState.LoadZ80(z80V1, bus48, cpu48);
        Assert.Equal(0x8200, cpu48.GetRegister("PC"));
        Assert.Equal(3, bus48.Ula.BorderColor);
        Assert.Equal(0xC3, bus48.Read(0x4000));
        Assert.Equal(0xC3, bus48.Read(0xFFFF));

        // 128K .sna + .z80 v3 load
        BuiltMachine built128 = ZxMachine.Create(ZxSpectrumModel.Spectrum128, new byte[ZxSpectrumModel.Spectrum128.RomSizeBytes]);
        ZxBus bus128 = (ZxBus)built128.Devices["bus"];
        CpuZ80 cpu128 = (CpuZ80)built128.Machine.Cpu;
        bus128.Out(0x7FFD, 0x03);
        bus128.Write(0xC010, 0x99);
        bus128.Ay!.WriteRegister(7, 0x38);
        cpu128.SetRegister("PC", 0xC000);
        cpu128.SetRegister("SP", 0xBFFF);

        byte[] sna128 = ZxSaveState.SaveSna(bus128, cpu128);
        Assert.Equal(ZxSaveState.Sna128ShortSize, sna128.Length);
        bus128.Reset();
        ZxSaveState.LoadSna(sna128, bus128, cpu128);
        Assert.Equal(0xC000, cpu128.GetRegister("PC"));
        Assert.Equal(3, bus128.Memory.RamPage);
        Assert.Equal(0x99, bus128.Read(0xC010));

        byte[] z80V3 = CreateSyntheticZ80V3_128(pc: 0xC100, port7ffd: 0x04, border: 6, ayReg7: 0x3E);
        ZxSaveState.LoadZ80(z80V3, bus128, cpu128);
        Assert.Equal(0xC100, cpu128.GetRegister("PC"));
        Assert.Equal(4, bus128.Memory.RamPage);
        Assert.Equal(6, bus128.Ula.BorderColor);
        Assert.Equal(0x3E, bus128.Ay!.ReadRegister(7));
        Assert.Equal(0x5A, bus128.Read(0xC000));
    }

    [Fact]
    public void ZxTapeDeck_ParsesTzxWithStandardTurboLoopsAndMetadata()
    {
        byte[] tzx = CreateSyntheticTzx();
        ZxTapeDeck deck = new();
        deck.Load("sample.tzx", tzx);

        Assert.True(deck.HasTape);
        Assert.Equal("sample.tzx", deck.TapeName);
        Assert.False(deck.IsPlaying);
        Assert.Equal(0.0, deck.ProgressPercent);

        deck.Play();
        Assert.True(deck.IsPlaying);
        deck.Advance(35_000);
        Assert.True(deck.ProgressPercent > 0.0);

        ZxSpectrumEmulatorSession session = new();
        if (session.HasValidRoms)
        {
            Assert.True(session.LoadTapeBytes("sample.tzx", tzx));
            Assert.True(session.GetTapeState().HasTape);
            Assert.Equal("sample.tzx", session.GetTapeState().TapeName);
        }
    }

    [Fact]
    public void ZxSpectrumPlus3_DskInsertEjectAndFdcIo_WorkCorrectly()
    {
        // Core +3 FDC I/O verification (independent of external ROM files)
        BuiltMachine builtPlus3 = ZxMachine.Create(ZxSpectrumModel.SpectrumPlus3, new byte[ZxSpectrumModel.SpectrumPlus3.RomSizeBytes]);
        ZxBus busPlus3 = (ZxBus)builtPlus3.Devices["bus"];
        Assert.NotNull(busPlus3.Fdc);

        DskImage dsk = DskImage.Load(CreateSyntheticDsk(), writable: false);
        busPlus3.Fdc.QueueDisk(0, dsk);
        busPlus3.Advance(10);
        Assert.Same(dsk, busPlus3.Fdc.Disk(0));

        // Motor bit 3 on port $1FFD and MSR read on $2FFD
        busPlus3.Out(0x1FFD, 0x08);
        Assert.True(busPlus3.Fdc.MotorOn);
        Assert.Equal(0x80, busPlus3.In(0x2FFD));

        // Issue Sense Drive Status (0x04, unit 0) on $3FFD and read ST3 result
        busPlus3.Out(0x3FFD, 0x04);
        busPlus3.Out(0x3FFD, 0x00);
        Assert.Equal(0xD0, busPlus3.In(0x2FFD));
        byte st3 = busPlus3.In(0x3FFD);
        Assert.NotEqual(0, st3 & 0x20); // Drive ready with motor on and disk inserted

        // ViewModel +3 insert/eject lifecycle
        ZxSpectrumEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using ZxSpectrumViewModel vm = new(session, settings, loc);

        if (!session.HasValidRoms)
        {
            return;
        }

        vm.SelectedModel = ZxSpectrumModel.SpectrumPlus3;
        Assert.True(vm.HasFloppyDrive);

        string tempDir = Path.Combine(Path.GetTempPath(), $"wpfapp4-zx-dsk-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string dskPath = Path.Combine(tempDir, "plus3.dsk");
            File.WriteAllBytes(dskPath, CreateSyntheticDsk());

            Assert.True(vm.InsertDisk(dskPath));
            Assert.True(vm.HasDiskInserted);
            Assert.Equal("plus3.dsk", vm.MountedDiskName);
            Assert.Equal(dskPath, vm.GetStatus().MountedDiskPath);

            Assert.True(vm.EjectDisk());
            Assert.False(vm.HasDiskInserted);
            Assert.Null(vm.GetStatus().MountedDiskPath);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ZxSpectrumViewModel_DebuggerController_ExposesZ80RegistersMemoryDisassemblyAndBreakpoints()
    {
        // Prefix instruction verification on DisassemblerZ80 (CB / ED / DD / FD / DDCB)
        byte[] prefixCode =
        [
            0xCB, 0x47,             // BIT 0,A
            0xED, 0xB0,             // LDIR
            0xDD, 0x21, 0x34, 0x12, // LD IX,$1234
            0xFD, 0x21, 0x78, 0x56, // LD IY,$5678
            0xDD, 0xCB, 0x02, 0x46  // BIT 0,(IX+$02) / (IX+2)
        ];
        string prefixDisasm = DisassemblerZ80.Disassemble(addr => addr < prefixCode.Length ? prefixCode[addr] : (byte)0x00, 0x0000, 5);
        Assert.Contains("BIT 0,A", prefixDisasm, StringComparison.Ordinal);
        Assert.Contains("LDIR", prefixDisasm, StringComparison.Ordinal);
        Assert.Contains("IX", prefixDisasm, StringComparison.Ordinal);
        Assert.Contains("IY", prefixDisasm, StringComparison.Ordinal);
        Assert.Contains("BIT 0,(IX", prefixDisasm, StringComparison.Ordinal);

        ZxSpectrumEmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        using ZxSpectrumViewModel vm = new(session, settings, loc);

        // Uninitialized session ReadRegisters returns empty
        Assert.Empty(session.ReadRegisters());

        IEmulatorDebuggerController debugger = Assert.IsAssignableFrom<IEmulatorDebuggerController>(vm);
        Assert.Equal("Zilog Z80", debugger.CpuArchitecture);
        Assert.False(debugger.IsDebuggerOpen);
        Assert.False(vm.ShowDebugger);

        // Breakpoint management works independently of ROM files
        Assert.True(debugger.ToggleBreakpoint(0x4010));
        Assert.True(debugger.ToggleBreakpoint(0x4002));
        Assert.Equal([0x4002, 0x4010], debugger.GetBreakpoints());
        Assert.False(debugger.ToggleBreakpoint(0x4002));
        Assert.Equal([0x4010], debugger.GetBreakpoints());
        debugger.ClearBreakpoints();
        Assert.Empty(debugger.GetBreakpoints());

        if (!session.HasValidRoms)
        {
            return;
        }

        // Registers & Memory & Disassembly via IEmulatorDebuggerController
        IReadOnlyList<CpuRegisterSnapshot> regs = debugger.ReadRegisters();
        string[] expectedNames = ["AF", "BC", "DE", "HL", "AF'", "BC'", "DE'", "HL'", "IX", "IY", "SP", "PC", "I", "R", "IFF1", "IFF2", "IM"];
        Assert.Equal(expectedNames.Length, regs.Count);
        foreach (string regName in expectedNames)
        {
            Assert.Contains(regs, r => r.Name == regName);
        }

        // Write a known byte sequence into RAM at $4000 and verify ReadMemory + DisassembleAt
        byte[] ramBefore = debugger.ReadMemory(0x4000, 16);
        Assert.Equal(16, ramBefore.Length);

        string romDisasm = debugger.DisassembleAt(0x0000, 4);
        Assert.False(string.IsNullOrWhiteSpace(romDisasm));
        Assert.Equal(4, romDisasm.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);

        // StepInstruction executes 1 instruction and advances TotalCycles
        long cyclesBefore = session.TotalCycles;
        debugger.StepInstruction();
        Assert.True(session.TotalCycles > cyclesBefore);

        // Debugger UI state refresh
        debugger.IsDebuggerOpen = true;
        Assert.True(vm.ShowDebugger);
        vm.Debugger.Refresh();
        CpuRegisterSnapshot shownPc = debugger.ReadRegisters().Single(static r => r.Name == "PC");
        List<RegisterCellViewModel> cells = [.. vm.Debugger.Groups.SelectMany(static g => g.Cells)];
        Assert.Equal($"${shownPc.Value:X4}", cells.Single(static c => c.Name == "PC").Text);
        Assert.Contains(cells, static c => c.Name == "AF'");
        Assert.Equal(8, vm.Debugger.Flags.Count);
        Assert.Contains("$4000:", vm.Debugger.MemoryHexDump, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(vm.Debugger.DisassemblyText));

        // Breakpoint hit check during StepAndPublishFrame
        // Step one instruction to capture the current PC, then step again to find the next PC we'll hit
        ZxSaveState saved = session.CaptureSaveState();
        debugger.StepInstruction();
        uint nextPc = debugger.ReadRegisters().First(r => r.Name == "PC").Value;
        session.RestoreSaveState(saved);

        Assert.True(debugger.ToggleBreakpoint((ushort)nextPc));
        bool hit = session.StepAndPublishFrame();
        Assert.True(hit);
        Assert.True(session.BreakpointHit);
        Assert.Equal(nextPc, debugger.ReadRegisters().First(r => r.Name == "PC").Value);
        debugger.ClearBreakpoints();
    }

    private static byte[] CreateSyntheticSna48(ushort pc, byte border)
    {
        byte[] sna = new byte[ZxSaveState.Sna48Size];
        ushort sp = 0xFF00;
        BinaryPrimitives.WriteUInt16LittleEndian(sna.AsSpan(23, 2), sp);
        sna[25] = 1; // IM 1
        sna[26] = (byte)(border & 7);
        sna[ZxSaveState.SnaHeaderSize + (sp - 0x4000)] = (byte)(pc & 0xFF);
        sna[ZxSaveState.SnaHeaderSize + (sp - 0x4000) + 1] = (byte)(pc >> 8);
        return sna;
    }

    private static byte[] CreateSyntheticZ80V1Compressed(ushort pc, byte border, byte fillByte)
    {
        using MemoryStream ms = new();
        byte[] header = new byte[30];
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6, 2), pc);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8, 2), 0xFF00);
        header[12] = (byte)(((border & 7) << 1) | 0x20); // compressed
        header[29] = 1; // IM 1
        ms.Write(header);

        // 49152 bytes compressed in chunks of 255 using ED ED <count> <value>
        int remaining = 3 * ZxMemory.BankSize;
        while (remaining > 0)
        {
            byte chunk = (byte)Math.Min(255, remaining);
            ms.WriteByte(0xED);
            ms.WriteByte(0xED);
            ms.WriteByte(chunk);
            ms.WriteByte(fillByte);
            remaining -= chunk;
        }

        ms.Write([0x00, 0xED, 0xED, 0x00]);
        return ms.ToArray();
    }

    private static byte[] CreateSyntheticZ80V3_128(ushort pc, byte port7ffd, byte border, byte ayReg7)
    {
        using MemoryStream ms = new();
        byte[] header = new byte[30];
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8, 2), 0xBFFF);
        header[12] = (byte)((border & 7) << 1);
        header[29] = 1;
        ms.Write(header);

        byte[] ext = new byte[2 + 54];
        BinaryPrimitives.WriteUInt16LittleEndian(ext.AsSpan(0, 2), 54);
        BinaryPrimitives.WriteUInt16LittleEndian(ext.AsSpan(2, 2), pc);
        ext[4] = 4; // 128K in v3
        ext[5] = port7ffd;
        ext[8] = 7; // FFFD
        ext[9 + 7] = ayReg7;
        ms.Write(ext);

        // Write RAM bank 4 (Z80 page 7) uncompressed filled with 0x5A
        byte[] blockHdr = new byte[3];
        BinaryPrimitives.WriteUInt16LittleEndian(blockHdr.AsSpan(0, 2), 0xFFFF);
        blockHdr[2] = (byte)(3 + (port7ffd & 7));
        ms.Write(blockHdr);
        byte[] page = new byte[ZxMemory.BankSize];
        Array.Fill(page, (byte)0x5A);
        ms.Write(page);
        return ms.ToArray();
    }

    private static byte[] CreateSyntheticTzx()
    {
        using MemoryStream ms = new();
        ms.Write("ZXTape!\x1A\x01\x14"u8);

        // 0x30 Text Description
        ms.WriteByte(0x30);
        ms.WriteByte(4);
        ms.Write("TEST"u8);

        // 0x31 Message Block
        ms.WriteByte(0x31);
        ms.WriteByte(1);
        ms.WriteByte(2);
        ms.Write("HI"u8);

        // 0x32 Archive Info
        ms.WriteByte(0x32);
        ms.Write([0x02, 0x00, 0x00, 0x00]);

        // 0x33 Hardware Type (1 entry)
        ms.WriteByte(0x33);
        ms.Write([0x01, 0x00, 0x00, 0x00]);

        // 0x35 Custom Info
        ms.WriteByte(0x35);
        ms.Write(new byte[16]);
        ms.Write([0x01, 0x00, 0x00, 0x00, 0x42]);

        // 0x21 Group Start + 0x12 Pure Tone + 0x13 Pulse Sequence + 0x22 Group End
        ms.WriteByte(0x21);
        ms.WriteByte(3);
        ms.Write("GRP"u8);

        ms.WriteByte(0x12);
        ms.Write([0x00, 0x08, 0x10, 0x00]); // 16 pulses of 2048 T-states

        ms.WriteByte(0x13);
        ms.Write([0x02, 0x9B, 0x02, 0xDF, 0x02]); // 667, 735

        ms.WriteByte(0x22);

        // 0x24 Loop Start (2x) + 0x14 Pure Data + 0x25 Loop End
        ms.WriteByte(0x24);
        ms.Write([0x02, 0x00]);
        ms.WriteByte(0x14);
        ms.Write([0x57, 0x03, 0xAE, 0x06, 0x08, 0x05, 0x00, 0x02, 0x00, 0x00, 0xAA, 0x55]);
        ms.WriteByte(0x25);

        // 0x11 Turbo Speed Data Block
        ms.WriteByte(0x11);
        ms.Write([0x78, 0x08, 0x9B, 0x02, 0xDF, 0x02, 0x57, 0x03, 0xAE, 0x06, 0x08, 0x00, 0x08, 0x0A, 0x00, 0x01, 0x00, 0x00, 0xFF]);

        // 0x10 Standard Speed Data Block
        ms.WriteByte(0x10);
        ms.Write([0x10, 0x00, 0x03, 0x00, 0xFF, 0x12, 0xED]);

        // 0x20 Pause
        ms.WriteByte(0x20);
        ms.Write([0x0A, 0x00]);

        return ms.ToArray();
    }

    private static byte[] CreateSyntheticDsk()
    {
        const int trackSize = 0x100 + 512;
        byte[] dsk = new byte[0x100 + trackSize];
        Encoding.ASCII.GetBytes("MV - CPCEMU Disk-File\r\nDisk-Info\r\n").CopyTo(dsk, 0);
        dsk[0x30] = 1; // 1 track
        dsk[0x31] = 1; // 1 head
        BinaryPrimitives.WriteUInt16LittleEndian(dsk.AsSpan(0x32, 2), trackSize);

        Encoding.ASCII.GetBytes("Track-Info\r\n").CopyTo(dsk, 0x100);
        dsk[0x114] = 2; // 512-byte sector
        dsk[0x115] = 1; // 1 sector
        dsk[0x118] = 0; // C
        dsk[0x119] = 0; // H
        dsk[0x11A] = 1; // R
        dsk[0x11B] = 2; // N
        return dsk;
    }
}
