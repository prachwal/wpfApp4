using WpfApp4.Emu.Abstractions.Configuration.Machines;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Modules.Trs80.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Trs80.Tests.Stubs;

namespace WpfApp4.Modules.Trs80.Tests;

/// <summary>Everything here runs on the built-in demo firmware, so no ROM file is needed.</summary>
public sealed class Trs80ViewModelTests : IDisposable
{
    private const string Banner = "TRS-80 DEMO - NO LEVEL II ROM";

    private readonly string _folder = Directory.CreateTempSubdirectory("trs80").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly Trs80EmulatorSession _session = new(_ => null);
    private readonly Trs80ViewModel _vm;

    public Trs80ViewModelTests()
    {
        _vm = Create(_session);
        _ = _vm.Start();
    }

    public void Dispose()
    {
        _vm.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private Trs80ViewModel Create(Trs80EmulatorSession session) => new(session, _settings, new StubLocalizationService());

    private void Run(int frames = 60)
    {
        for (int i = 0; i < frames; i++)
        {
            _vm.StepSingleFrame();
        }
    }

    private string Screen => _vm.GetStatus().ScreenText!;

    private string PathOf(string name) => Path.Combine(_folder, name);

    private string NewDisk()
    {
        string path = PathOf("disk.dsk");
        File.WriteAllBytes(path, new byte[FloppyFormats.Trs80Ssdd.ImageSize]);
        return path;
    }

    [Fact]
    public void ConfigurationAppliesHardwareAndRejectsImpossibleRam()
    {
        Assert.True(_vm.RomSets.Check("trs80-model-1", "demo")!.IsAvailable);
        Assert.Contains("system", _vm.RomSets.Check("trs80-model-1", "level2")!.Missing);
        var config = _vm.Configuration with
        {
            Parameters = new Dictionary<string, string> { ["ram"] = "16", ["romSet"] = "demo", ["expansion"] = "off" },
        };
        Assert.True(_vm.SetConfiguration(config));
        Assert.True(_vm.Reset());
        Assert.Equal(16, _session.RamKb);
        Assert.False(_session.HasExpansionInterface);
        Assert.True(_vm.SetConfiguration(config.WithNumberParameter(MachineConfiguration.RamParameter, 48)));
        Assert.True(_vm.Reset());
        Assert.NotNull(_vm.ConfigurationRefusal);
        Assert.Equal(16, _session.RamKb);
        Assert.False(_session.HasExpansionInterface);
    }

    [Fact]
    public void WithoutLevel2Rom_ShouldSayWhatIsMissingAndRunTheDemo()
    {
        Assert.Equal("trs80-demo", _vm.SelectedProfileId);
        Assert.Equal("Trs80_RomMissing", _vm.StatusMessage);
        Assert.Contains("Trs80_RomMissing", _vm.RomNotesText, StringComparison.Ordinal);
        Run();
        Assert.Equal(Banner, Screen);

        _vm.StatusMessage = string.Empty;
        Assert.False(_vm.SelectProfile("trs80-level2"));
        Assert.Equal("trs80-demo", _vm.SelectedProfile!.Id);
        Assert.Equal("Trs80_RomMissing", _vm.StatusMessage);
    }

    [Fact]
    public void RomOfWrongSizeIsIgnored_AndARightSizedOneIsUsed()
    {
        string rom = PathOf("level2.rom");
        File.WriteAllBytes(rom, new byte[100]);
        Assert.Equal("trs80-demo", new Trs80EmulatorSession(name => name == Trs80EmulatorSession.Level2RomFile ? rom : null).SelectedProfileId);

        File.WriteAllBytes(rom, new byte[0x3000]);
        Assert.Equal("trs80-level2", new Trs80EmulatorSession(name => name == Trs80EmulatorSession.Level2RomFile ? rom : null).SelectedProfileId);
    }

    [Fact]
    public void TypingIsEchoed_AndTooLongTextIsRefusedAsAWhole()
    {
        Run();
        Assert.True(_vm.SendText("hello {skipped}"));
        Run(90);
        Assert.Equal(Banner + "\nHELLO SKIPPED", Screen);

        Assert.False(_vm.SendText(new string('A', 4097)));
        Assert.False(_vm.SendText("{}"));
    }

    [Fact]
    public void SaveStateRestoresScreenPendingKeysAndRam()
    {
        _vm.SelectedRamKb = 16;
        Run();
        Assert.True(_vm.SendText("AB"));
        Assert.True(_vm.SaveStateToFile(PathOf("s.trsstate")));
        _vm.SelectedRamKb = 48;
        Run();
        Assert.True(_vm.SendText("ZZ"));
        Run();

        Assert.True(_vm.LoadStateFromFile(PathOf("s.trsstate")));
        Run();

        Assert.Equal(Banner + "\nAB", Screen);
        Assert.Equal(16, _vm.SelectedRamKb);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Version\":1,\"ProfileId\":\"trs80-demo\"}")]
    public void BrokenStateFileIsRejectedAndMachineKeepsRunning(string content)
    {
        Run();
        File.WriteAllText(PathOf("bad.trsstate"), content);

        Assert.False(_vm.LoadStateFromFile(PathOf("bad.trsstate")));

        Assert.True(_vm.SendText("X"));
        Run();
        Assert.Equal(Banner + "\nX", Screen);
    }

    [Fact]
    public void RejectedForeignCpuStateLeavesTheRunningMachineAndRecorderAlone()
    {
        Run();
        Assert.True(_vm.SaveStateToFile(PathOf("s.trsstate")));
        string json = File.ReadAllText(PathOf("s.trsstate"));
        string foreign = json.Replace("\"CpuName\":\"", "\"CpuName\":\"other", StringComparison.Ordinal);
        Assert.NotEqual(json, foreign);
        File.WriteAllText(PathOf("s.trsstate"), foreign);
        Assert.True(_vm.LoadTape(PathOf("tape.wav")));
        Assert.True(_vm.TapeControl("record"));

        Assert.False(_vm.LoadStateFromFile(PathOf("s.trsstate")));

        Assert.Equal(CassetteMode.Recording, _session.ReadTapeStatus().Mode);
        Assert.True(_vm.SendText("X"));
        Run();
        Assert.Equal(Banner + "\nX", Screen);
    }

    [Fact]
    public void RamSizesAreExclusive_PowerCycle_AndArePersisted()
    {
        Run();
        Assert.True(_vm.SendText("A"));
        Run();

        Assert.True(_vm.SetExpansionAttached("ram4", true));
        Assert.True(_vm.SetExpansionAttached("ram16", true));
        Run();

        Assert.Equal("ram16", Assert.Single(_vm.Expansions, e => e.IsAttached && e.Id.StartsWith("ram", StringComparison.Ordinal)).Id);
        Assert.Equal(Banner, Screen);
        Assert.Equal("16", _settings.Current.MachineProfiles["trs80.ram"]);
        using Trs80ViewModel restored = Create(new Trs80EmulatorSession(_ => null));
        Assert.Equal(16, restored.SelectedRamKb);
        Assert.True(_vm.SetExpansionAttached("ram16", false));
        Assert.Equal(48, _vm.SelectedRamKb);
        Assert.False(_vm.SetExpansionAttached("ram48", true));
        Assert.False(_vm.SetExpansionAttached("ram99", true));
    }

    [Fact]
    public void DiskStartsProtected_CanBeUnprotected_AndSurvivesReset()
    {
        Assert.False(_vm.SetExpansionAttached("drive-0-write", true));
        string path = NewDisk();

        Assert.True(_vm.InsertDisk(path));
        Assert.Equal(path, _vm.GetStatus().MountedDiskPath);
        Assert.False(_vm.DriveSlots[0].IsWritable);
        Assert.True(_vm.SetExpansionAttached("drive-0-write", true));
        Assert.True(_vm.DriveSlots[0].IsWritable);
        Assert.True(_vm.Reset());
        Assert.True(_vm.PowerOn());
        Assert.Equal(path, _vm.GetStatus().MountedDiskPath);

        Assert.True(_vm.EjectDisk());
        Assert.Null(_vm.GetStatus().MountedDiskPath);
        Assert.False(_vm.EjectDisk());
    }

    [Fact]
    public void ThereAreFourDriveSlots_AndOnlyDriveZeroIsFittedAtFirst()
    {
        Assert.Equal([0, 1, 2, 3], _vm.DriveSlots.Select(s => s.Number));
        Assert.Equal([true, false, false, false], _vm.DriveSlots.Select(s => s.IsConnected));
        Assert.True(_vm.HasExpansionInterface);
        Assert.Equal(["printer-fx80", "printer-fx100"], _vm.CopyExpansionIds);
        Assert.Equal(
            ["expansion-interface", "ram4", "ram16", "ram32", "drive-0", "drive-1", "drive-2", "drive-3",
             "drive-0-write", "drive-1-write", "drive-2-write", "drive-3-write", "printer-fx80", "printer-fx100"],
            _vm.Expansions.Select(e => e.Id));
    }

    [Fact]
    public void PrinterStaysSelectedAndKeepsItsJobAcrossRamAndInterfaceRebuilds()
    {
        Assert.True(_vm.SetExpansionAttached("printer-fx80", true));
        _session.PrinterForTests.Write(0x41);
        Assert.Equal(1, _vm.PrinterStatus?.BytesReceived);

        _vm.SelectedRamKb = 16;
        Assert.Equal([0x41], _vm.RawPrintout());

        _vm.HasExpansionInterface = false;
        Assert.Null(_vm.PrinterStatus);
        Assert.False(Assert.Single(_vm.Expansions, expansion => expansion.Id == "printer-fx80").IsAvailable);
        Assert.Equal([0x41], _vm.RawPrintout());

        _vm.HasExpansionInterface = true;
        Assert.Equal("fx80", _vm.PrinterStatus?.ProfileId);
        Assert.Equal([0x41], _vm.RawPrintout());
    }

    [Fact]
    public void ADiskGoesOnlyIntoAFittedDrive_AndEverySlotKeepsItsOwn()
    {
        string path = NewDisk();
        Assert.False(_vm.InsertDisk(path, 2));
        Assert.Equal("Trs80_NoDriveFormat:2", _vm.StatusMessage);
        Assert.False(_vm.InsertDisk(path, 4));
        Assert.False(_vm.InsertDisk(path, -1));

        Assert.True(_vm.SetExpansionAttached("drive-2", true));
        Assert.True(_vm.InsertDisk(path, 2));

        Assert.Contains("disk.dsk", _vm.DriveSlots[2].StatusText, StringComparison.Ordinal);
        Assert.Contains("disk.dsk", _vm.Expansions.Single(e => e.Id == "drive-2").Name, StringComparison.Ordinal);
        Assert.Equal("Trs80_NoDisk", _vm.DriveSlots[0].StatusText);
        Assert.Null(_vm.GetStatus().MountedDiskPath); // the status line reports drive 0
        Assert.True(_vm.EjectDisk(2));
        Assert.False(_vm.EjectDisk(1));
    }

    [Fact]
    public void FittingADrivePowerCyclesAndKeepsOtherDisks_RemovingItDropsItsDisk()
    {
        string path = NewDisk();
        Assert.True(_vm.InsertDisk(path));
        Run();
        Assert.True(_vm.SendText("A"));
        Run();

        _vm.DriveSlots[1].IsConnected = true;
        Run();

        Assert.Equal(Banner, Screen);
        Assert.Equal(path, _vm.GetStatus().MountedDiskPath);
        Assert.True(_vm.InsertDisk(path, 1));

        _vm.DriveSlots[1].IsConnected = false;
        _vm.DriveSlots[1].IsConnected = true;
        Assert.Equal("Trs80_NoDisk", _vm.DriveSlots[1].StatusText);
    }

    [Fact]
    public void RemovingTheExpansionInterfaceLimitsMemoryAndTakesTheDrivesAway()
    {
        string path = NewDisk();
        Assert.True(_vm.InsertDisk(path));

        _vm.HasExpansionInterface = false;
        Run();

        Assert.False(_vm.HasExpansionInterface);
        Assert.Equal(16, _vm.SelectedRamKb);
        Assert.Equal([4, 16], _vm.AvailableRamSizes);
        Assert.Equal(0xFF, _vm.ReadMemory(0x37E0, 1)[0]);
        Assert.Equal(Banner, Screen);
        Assert.All(_vm.DriveSlots, slot => Assert.False(slot.CanUseDisk));
        Assert.Null(_vm.GetStatus().MountedDiskPath);
        Assert.False(_vm.InsertDisk(path));
        Assert.Equal("Trs80_NeedsInterface", _vm.StatusMessage);
        Assert.False(_vm.SetExpansionAttached("ram32", true));
        Assert.False(_vm.SetExpansionAttached("drive-1", true));
        Assert.False(_vm.Expansions.Single(e => e.Id == "ram32").IsAvailable);
        Assert.Equal("Trs80_NeedsInterface", _vm.Expansions.Single(e => e.Id == "drive-0").UnavailableReason);

        // The disk stayed in its drive and is back with the interface.
        Assert.True(_vm.SetExpansionAttached("expansion-interface", true));
        Assert.Equal([4, 16, 32, 48], _vm.AvailableRamSizes);
        Assert.Equal(path, _vm.GetStatus().MountedDiskPath);
        Assert.True(_vm.SetExpansionAttached("ram32", true));
    }

    [Fact]
    public void HardwareChoiceIsPersisted()
    {
        Assert.True(_vm.SetExpansionAttached("drive-3", true));
        using (Trs80ViewModel restored = Create(new Trs80EmulatorSession(_ => null)))
        {
            Assert.Equal([true, false, false, true], restored.DriveSlots.Select(s => s.IsConnected));
        }

        _vm.HasExpansionInterface = false;
        _vm.SelectedRamKb = 4;
        using Trs80ViewModel bare = Create(new Trs80EmulatorSession(_ => null));
        Assert.False(bare.HasExpansionInterface);
        Assert.Equal(4, bare.SelectedRamKb);
    }

    [Fact]
    public void SaveStateCarriesTheExpansionInterfaceChoice_AndRejectsImpossibleMemory()
    {
        _vm.HasExpansionInterface = false;
        Run();
        Assert.True(_vm.SaveStateToFile(PathOf("bare.trsstate")));
        _vm.HasExpansionInterface = true;
        _vm.SelectedRamKb = 48;

        Assert.True(_vm.LoadStateFromFile(PathOf("bare.trsstate")));
        Assert.False(_vm.HasExpansionInterface);
        Assert.Equal(16, _vm.SelectedRamKb);

        _vm.HasExpansionInterface = true;
        _vm.SelectedRamKb = 48;
        Assert.True(_vm.SaveStateToFile(PathOf("full.trsstate")));
        string impossible = File.ReadAllText(PathOf("full.trsstate"))
            .Replace("\"ExpansionInterface\":true", "\"ExpansionInterface\":false", StringComparison.Ordinal);
        File.WriteAllText(PathOf("full.trsstate"), impossible);
        Assert.False(_vm.LoadStateFromFile(PathOf("full.trsstate")));
        Assert.True(_vm.HasExpansionInterface);
    }

    [Theory]
    [InlineData("bad.dsk")]
    [InlineData("bad.dmk")]
    [InlineData("missing.dsk")]
    public void BrokenDiskImagesAreRefused(string name)
    {
        if (name != "missing.dsk")
        {
            File.WriteAllText(PathOf(name), "not a disk");
        }

        Assert.False(_vm.InsertDisk(PathOf(name)));
        Assert.Null(_vm.GetStatus().MountedDiskPath);
    }

    [Fact]
    public void NewTapeCanBeRecorded_ExistingTapeIsProtected()
    {
        Run();
        string tape = PathOf("tape.wav");
        Assert.False(_vm.TapeControl("play"));
        Assert.False(_vm.LoadTape(PathOf("tape.cas")));

        Assert.True(_vm.LoadTape(tape));
        Assert.True(_vm.TapeControl("record"));
        Assert.Contains(nameof(CassetteMode.Recording), _vm.GetStatus().TapeState, StringComparison.Ordinal);
        Assert.True(_vm.TapeControl("stop"));
        Assert.True(_vm.TapeControl("eject"));

        Assert.True(_vm.LoadTape(tape));
        Assert.False(_vm.TapeControl("record"));
        Assert.Equal("Trs80_TapeProtected", _vm.StatusMessage);
        Assert.True(_vm.TapeControl("play"));
        Assert.True(_vm.TapeControl("rewind"));
        Assert.False(_vm.TapeControl("nonsense"));
    }

    [Fact]
    public void DebuggerShowsZ80RegistersAndStopsAtBreakpoint()
    {
        Run();
        Assert.Contains(_vm.ReadRegisters(), r => r.Name == "IX");
        Assert.True(_vm.ToggleBreakpoint(0x0070)); // the demo's entry point, reached again through NMI

        Assert.True(_vm.Reset());
        _vm.StepSingleFrame();

        Assert.Equal(0x0070u, _vm.ReadRegisters().Single(r => r.Name == "PC").Value);
        Assert.Contains("LD SP", _vm.DisassembleAt(0x0070, 1), StringComparison.Ordinal);
        Assert.Equal(0xFF, _vm.ReadMemory(0x37E0, 1)[0]);
    }

    [Fact]
    public void PictureHasTheSameSizeIn32And64Columns()
    {
        Assert.Equal((512, 256), (_session.FrameWidth, _session.FrameHeight));
        Run();

        Assert.True(_vm.SaveScreenshotToFile(PathOf("s.png")));
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], File.ReadAllBytes(PathOf("s.png")).Take(4).ToArray());
        Assert.NotNull(_vm.ScreenImage);
        Assert.False(_vm.StartWavRecording(PathOf("s.wav")));
    }

    [Fact]
    public void CharacterRomGivesTheOriginalRasterAndBlockGraphics()
    {
        string rom = PathOf("cg.f12");
        byte[] bytes = new byte[1536];
        bytes['T' * 12] = 0x01; // 'T', first row: leftmost dot
        File.WriteAllBytes(rom, bytes);
        Trs80EmulatorSession session = new(name => name == Trs80EmulatorSession.CharacterRomFile ? rom : null);

        Assert.True(session.HasCharacterRom);
        Assert.Equal((512, 192), (session.FrameWidth, session.FrameHeight));
        for (int i = 0; i < 10; i++)
        {
            _ = session.StepFrame();
        }

        uint[] pixels = new uint[512 * 192];
        long version = -1;
        Assert.True(session.TryRender(ref version, pixels));
        Assert.NotEqual(pixels[1], pixels[0]); // the banner starts with 'T'
    }

    [Fact]
    public void ModuleRegistersViewModelAsRuntimeController()
    {
        Trs80Module module = new();
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService>(_settings);
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();

        IEmulatorRuntimeController controller = provider.GetRequiredService<IEmulatorRuntimeController>();

        Assert.Same(provider.GetRequiredService<Trs80ViewModel>(), controller);
        Assert.Equal("trs80", controller.MachineId);
        Assert.Equal("trs80", module.Id);
    }
}
