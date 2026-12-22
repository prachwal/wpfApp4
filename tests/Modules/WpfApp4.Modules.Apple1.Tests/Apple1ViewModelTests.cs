using WpfApp4.Emu.Abstractions.Configuration.Machines;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Machines.Apple1;
using WpfApp4.Modules.Apple1.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Apple1.Tests.Stubs;

namespace WpfApp4.Modules.Apple1.Tests;

/// <summary>Everything here runs on the built-in MiniMonitor, so no ROM file is needed.</summary>
public sealed class Apple1ViewModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("apple1").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly StubClipboardService _clipboard = new();
    private readonly Apple1EmulatorSession _session = new(_ => null);
    private readonly Apple1ViewModel _vm;

    public Apple1ViewModelTests()
    {
        _vm = Create(_session);
        _ = _vm.Start();
    }

    public void Dispose()
    {
        _vm.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private Apple1ViewModel Create(Apple1EmulatorSession session) => new(session, _settings, new StubLocalizationService(), _clipboard);

    private void Run(int frames = 60)
    {
        for (int i = 0; i < frames; i++)
        {
            _vm.StepSingleFrame();
        }
    }

    private string Screen => _vm.GetStatus().ScreenText!;

    private string PathOf(string name) => Path.Combine(_folder, name);

    [Fact]
    public void ConfigurationAppliesRamAndRefusesMissingFirmware()
    {
        Assert.True(_vm.RomSets.Check("apple1", "minimonitor")!.IsAvailable);
        Assert.Contains("monitor", _vm.RomSets.Check("apple1", "woz")!.Missing);
        Assert.True(_vm.SetConfiguration(_vm.Configuration.WithNumberParameter(MachineConfiguration.RamParameter, 16)));
        Assert.True(_vm.Reset());
        Assert.Equal(16, _session.RamKb);
        var active = _vm.ActiveConfiguration;
        Assert.True(_vm.SetConfiguration(Apple1Configurations.Catalog.Presets[0]));
        Assert.True(_vm.Reset());
        Assert.NotNull(_vm.ConfigurationRefusal);
        Assert.Same(active, _vm.ActiveConfiguration);
        Assert.Equal(16, _session.RamKb);
    }

    [Fact]
    public void WithoutRoms_StartsMiniMonitorAndRefusesOtherProfiles()
    {
        Run();

        Assert.Equal("apple1-minimonitor", _vm.SelectedProfileId);
        Assert.Equal("\\FF00", Screen);
        Assert.False(_vm.SelectProfile("apple1-woz"));
        Assert.False(_vm.SelectProfile("nope"));
        Assert.Equal("apple1-minimonitor", _vm.SelectedProfileId);
        Assert.Equal("apple1-minimonitor", _vm.SelectedProfile!.Id);
        Assert.Contains("apple1-woz.rom", _vm.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void RamCardsAreExclusive_PowerCycle_AndArePersisted()
    {
        Run();
        Assert.True(_vm.SendText("A"));
        Run();
        Assert.DoesNotContain(_vm.Expansions, e => e.IsAttached);

        Assert.True(_vm.SetExpansionAttached("ram16", true));
        Assert.True(_vm.SetExpansionAttached("ram32", true));
        Run();

        Assert.Equal("ram32", Assert.Single(_vm.Expansions, e => e.IsAttached).Id);
        Assert.Equal(32, _vm.SelectedRamKb);
        Assert.Equal("\\FF00", Screen);
        Assert.Equal("32", _settings.Current.MachineProfiles["apple1.ram"]);
        using Apple1ViewModel restored = Create(new Apple1EmulatorSession(_ => null));
        Assert.Equal(32, restored.SelectedRamKb);

        Assert.True(_vm.SetExpansionAttached("ram16", false));
        Assert.Equal(32, _vm.SelectedRamKb);
        Assert.True(_vm.SetExpansionAttached("ram32", false));
        Assert.Equal(4, _vm.SelectedRamKb);
        Assert.False(_vm.SetExpansionAttached("ram4", true));
        Assert.False(_vm.SetExpansionAttached("ram64", true));
        _vm.SelectedRamKb = 7;
        Assert.Equal(4, _vm.SelectedRamKb);
    }

    [Fact]
    public void SaveStateCarriesTheRamSize()
    {
        Run();
        _vm.SelectedRamKb = 48;
        Assert.True(_vm.SaveStateToFile(PathOf("s.a1state")));
        _vm.SelectedRamKb = 4;

        Assert.True(_vm.LoadStateFromFile(PathOf("s.a1state")));

        Assert.Equal(48, _vm.SelectedRamKb);
    }

    [Fact]
    public void KrusaderProfileNeedsItsRom()
    {
        Assert.False(_vm.SelectProfile("apple1-krusader"));
        Assert.Equal(["apple1-krusader.rom"], _session.MissingRoms("apple1-krusader"));

        byte[] image = new byte[0x1000];
        Emu.Machines.Apple1.Apple1MiniMonitor.CreateRom().CopyTo(image, 0xF00);
        string path = PathOf("krusader.rom");
        File.WriteAllBytes(path, image);
        Apple1EmulatorSession session = new(name => name == Apple1EmulatorSession.KrusaderRomFile ? path : null);

        Assert.True(session.SelectProfile("apple1-krusader"));
    }

    [Fact]
    public void KrusaderWarnsUntilEnoughMemoryIsFitted()
    {
        string path = PathOf("krusader.rom");
        byte[] image = new byte[0x1000];
        Emu.Machines.Apple1.Apple1MiniMonitor.CreateRom().CopyTo(image, 0xF00);
        File.WriteAllBytes(path, image);
        using Apple1ViewModel vm = Create(new Apple1EmulatorSession(name => name == Apple1EmulatorSession.KrusaderRomFile ? path : null));

        Assert.True(vm.SelectProfile("apple1-krusader"));
        Assert.Equal("Apple1_KrusaderNeedsRam", vm.StatusMessage);
        Assert.Contains("Apple1_KrusaderNeedsRam", vm.RomNotesText, StringComparison.Ordinal);
        Assert.Equal(4, vm.SelectedRamKb);

        vm.SelectedRamKb = 16;

        Assert.Equal(string.Empty, vm.StatusMessage);
        Assert.DoesNotContain("Apple1_KrusaderNeedsRam", vm.RomNotesText, StringComparison.Ordinal);
    }

    [Fact]
    public void TelemetryShowsFramesPerSecond() => Assert.Equal(
        "1.023 MHz • 30.0 FPS (50%) • 2.0M cyc",
        RasterMachineViewModel.FormatTelemetry(Apple1Machine.ClockHz, 30, 60, 2_000_000));

    [Fact]
    public void RomsOfWrongSizeAreIgnored()
    {
        string bad = PathOf("short.rom");
        File.WriteAllBytes(bad, new byte[10]);

        Apple1EmulatorSession session = new(_ => bad);

        Assert.Equal("apple1-minimonitor", session.SelectedProfileId);
        Assert.False(session.HasCharacterRom);
        Assert.False(session.HasCassetteProm);
        Assert.Equal(["apple1-woz.rom", "apple1-integer-basic.rom"], session.MissingRoms("apple1-basic"));
    }

    [Fact]
    public void PasteIsTypedCompletelyAndUppercased()
    {
        Run();
        _clipboard.Text = "abc\r\ndef";

        _vm.PasteListingCommand.Execute(null);
        Run();

        Assert.Equal("\\FF00\nABC\\FF00\nDEF", Screen);
    }

    [Fact]
    public void PasteThatDoesNotFitIsRefusedAsAWhole()
    {
        Run();

        Assert.False(_vm.SendText(new string('A', Apple1EmulatorSession.MaxPendingInput + 1)));
        Assert.Equal(0, _session.PendingInputCount);

        File.WriteAllText(PathOf("big.txt"), new string('A', Apple1EmulatorSession.MaxPendingInput + 1));
        Assert.False(_vm.LoadListingFile(PathOf("big.txt")));
        Assert.False(_vm.LoadListingFile(PathOf("missing.txt")));
    }

    [Fact]
    public void FormFeedClearsTheScreen_AndResetKeepsRamAndScreen()
    {
        Run();
        Assert.True(_vm.SendText("A"));
        Run();

        Assert.True(_vm.Reset());
        Run();
        // The monitor restarts and prints its prompt where the cursor was.
        Assert.Equal("\\FF00\nA\\FF00", Screen);

        Assert.True(_vm.SendText("\f"));
        Assert.Equal(string.Empty, Screen);
    }

    [Fact]
    public void PowerCycleClearsRamAndScreen()
    {
        Run();
        Assert.True(_vm.SendText("A"));
        Run();
        _ = _vm.PowerOff();
        Assert.False(_vm.SendText("x"));
        _ = _vm.PowerOn();
        Run();

        Assert.Equal("\\FF00", Screen);
        Assert.Equal(0, _vm.ReadMemory(0x0300, 1)[0]);
    }

    [Fact]
    public void SaveStateRestoresScreenAndPendingPaste()
    {
        Run();
        Assert.True(_vm.SendText("HELLO"));
        Assert.True(_vm.SaveStateToFile(PathOf("s.a1state")));
        Run();
        Assert.True(_vm.SendText("ZZ"));
        Run();

        Assert.True(_vm.LoadStateFromFile(PathOf("s.a1state")));
        Run();

        Assert.Equal("\\FF00\nHELLO", Screen);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Version\":1,\"ProfileId\":\"apple1-minimonitor\"}")]
    public void BrokenStateFileIsRejectedAndMachineKeepsRunning(string content)
    {
        Run();
        File.WriteAllText(PathOf("bad.a1state"), content);

        Assert.False(_vm.LoadStateFromFile(PathOf("bad.a1state")));

        Assert.True(_vm.SendText("X"));
        Run();
        Assert.Equal("\\FF00\nX", Screen);
    }

    [Fact]
    public void StateWithBrokenTerminalIsRejected()
    {
        Run();
        Assert.True(_vm.SaveStateToFile(PathOf("s.a1state")));
        string json = File.ReadAllText(PathOf("s.a1state"));
        string broken = System.Text.RegularExpressions.Regex.Replace(json, "\"Cursor\":\\d+", "\"Cursor\":5000");
        Assert.NotEqual(json, broken);
        File.WriteAllText(PathOf("s.a1state"), broken);

        Assert.False(_vm.LoadStateFromFile(PathOf("s.a1state")));
        Assert.Equal("\\FF00", Screen);
    }

    [Fact]
    public void NewTapeCanBeRecorded_ExistingTapeIsProtected()
    {
        Run();
        string tape = PathOf("tape.wav");
        Assert.False(_vm.TapeControl("play"));

        Assert.True(_vm.LoadTape(tape));
        Assert.Equal(tape, _vm.GetStatus().MountedTapePath);
        Assert.True(_vm.TapeControl("record"));
        Assert.Contains(nameof(CassetteMode.Recording), _vm.GetStatus().TapeState, StringComparison.Ordinal);
        Run(30);
        Assert.True(_vm.TapeControl("stop"));
        Assert.True(new FileInfo(tape).Length > 44);
        Assert.True(_vm.TapeControl("eject"));
        Assert.Null(_vm.GetStatus().MountedTapePath);

        Assert.True(_vm.LoadTape(tape));
        long length = new FileInfo(tape).Length;
        Assert.False(_vm.TapeControl("record"));
        Assert.True(_vm.TapeControl("play"));
        Assert.False(_vm.TapeControl("nonsense"));
        Assert.True(_vm.TapeControl("rewind"));
        Assert.Equal(length, new FileInfo(tape).Length);
    }

    [Theory]
    [InlineData("tape.tap")]
    [InlineData("tape.txt")]
    public void OtherTapeFormatsAreRefused(string name) => Assert.False(_vm.LoadTape(PathOf(name)));

    [Fact]
    public void BrokenWavIsRefused()
    {
        File.WriteAllText(PathOf("bad.wav"), "not a wave file");

        Assert.False(_vm.LoadTape(PathOf("bad.wav")));
        Assert.Null(_vm.GetStatus().MountedTapePath);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PowerCycleAndExitSaveARunningRecording(bool exit)
    {
        Run();
        string tape = PathOf("tape.wav");
        Assert.True(_vm.LoadTape(tape));
        Assert.True(_vm.TapeControl("record"));
        Run(30);

        if (exit)
        {
            _vm.Dispose();
        }
        else
        {
            _ = _vm.PowerOn();
        }

        Assert.True(new FileInfo(tape).Length > 1000);
    }

    [Fact]
    public void PowerOffSavesARunningRecording()
    {
        Run();
        string tape = PathOf("tape.wav");
        Assert.True(_vm.LoadTape(tape));
        Assert.True(_vm.TapeControl("record"));
        Run(30);

        _ = _vm.PowerOff();

        Assert.True(new FileInfo(tape).Length > 1000);
    }

    [Fact]
    public void FailedRecordingSaveDoesNotBreakPowerOrProfileChange()
    {
        Run();
        string tape = PathOf("tape.wav");
        Assert.True(_vm.LoadTape(tape));
        Assert.True(_vm.TapeControl("record"));
        Run(30);

        using (FileStream locked = new(tape, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _ = _vm.PowerOff();
            Assert.True(_vm.PowerOn());
            Assert.True(_session.SelectProfile("apple1-minimonitor"));
        }

        // The recording stayed in memory and can be saved once the file is free.
        Assert.True(_vm.TapeControl("stop"));
        Assert.True(new FileInfo(tape).Length > 1000);
    }

    [Fact]
    public void DebuggerStopsAtBreakpointAndMemoryViewHasNoSideEffects()
    {
        Run();
        Assert.True(_vm.SendText("Q"));
        _ = _vm.ReadMemory(0xD010, 4);
        _ = _vm.ReadMemory(0xC000, 16);
        _ = _vm.DisassembleAt(0xD010, 2);
        Run();
        Assert.Equal("\\FF00\nQ", Screen);

        Assert.True(_vm.ToggleBreakpoint(0xFF30)); // LDA $D010, reached only once a key arrived
        Assert.True(_vm.SendText("R"));
        _vm.StepSingleFrame();
        Assert.Equal(0xFF30u, _vm.ReadRegisters().Single(r => r.Name == "PC").Value);
        _vm.StepInstruction();
        Assert.Equal((uint)('R' | 0x80), _vm.ReadRegisters().Single(r => r.Name == "A").Value);
    }

    [Fact]
    public void PictureUsesBuiltInFontWhenCharacterRomIsMissing()
    {
        Assert.False(_session.HasCharacterRom);
        Assert.Equal((320, 384), (_session.FrameWidth, _session.FrameHeight));
        Run();

        Assert.True(_vm.SaveScreenshotToFile(PathOf("s.png")));
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], File.ReadAllBytes(PathOf("s.png")).Take(4).ToArray());
        Assert.NotNull(_vm.ScreenImage);
        Assert.False(_vm.StartWavRecording(PathOf("s.wav")));
    }

    [Fact]
    public void CharacterRomGivesTheOriginalRaster()
    {
        string rom = PathOf("2513.bin");
        byte[] bytes = new byte[1024];
        bytes[('A' * 8) + 0] = 0b0000_0010; // leftmost dot of the first row
        File.WriteAllBytes(rom, bytes);
        Apple1EmulatorSession session = new(name => name == Apple1EmulatorSession.CharacterRomFile ? rom : null);

        Assert.True(session.HasCharacterRom);
        Assert.Equal((280, 192), (session.FrameWidth, session.FrameHeight));
        _ = session.TypeText("A");
        for (int i = 0; i < 30; i++)
        {
            _ = session.StepFrame();
        }

        uint[] pixels = new uint[280 * 192];
        long version = -1;
        Assert.True(session.TryRender(ref version, pixels));
        // "\FF00" fills row 0, the echoed 'A' is the first cell of row 1.
        Assert.NotEqual(pixels[(8 * 280) + 1], pixels[8 * 280]);
    }

    [Fact]
    public void LocalRomsBootTheWozMonitor()
    {
        // Uses whatever the user has in roms/apple1; with no ROM there is nothing to check.
        Apple1EmulatorSession session = new();
        if (session.SelectedProfileId != "apple1-woz")
        {
            return;
        }

        for (int i = 0; i < 60; i++)
        {
            _ = session.StepFrame();
        }

        Assert.Equal("\\", session.ReadScreenText());
    }

    [Fact]
    public void ModuleRegistersViewModelAsRuntimeController()
    {
        Apple1Module module = new();
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService>(_settings);
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        services.AddSingleton<IClipboardService>(_clipboard);
        module.RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();

        IEmulatorRuntimeController controller = provider.GetRequiredService<IEmulatorRuntimeController>();

        Assert.Same(provider.GetRequiredService<Apple1ViewModel>(), controller);
        Assert.Equal("apple1", controller.MachineId);
        Assert.Equal("apple1", module.Id);
        Assert.IsNotType<IEmulatorProgramController>(controller, exactMatch: false);
    }
}
