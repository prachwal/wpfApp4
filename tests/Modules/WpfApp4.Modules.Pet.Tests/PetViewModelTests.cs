using System.IO;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Machines.Pet;
using WpfApp4.Modules.Pet.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Plus4.Tests.Stubs;

namespace WpfApp4.Modules.Pet.Tests;

/// <summary>Needs the real ROMs in the ignored <c>roms/pet</c> folder.</summary>
public sealed class PetRomFactAttribute : FactAttribute
{
    public PetRomFactAttribute()
    {
        using PetEmulatorSession session = new();
        if (!session.HasMachine)
        {
            Skip = "No PET ROMs in roms/pet.";
        }
    }
}

public class SuperPetFactAttribute : FactAttribute
{
    public SuperPetFactAttribute()
    {
        using PetEmulatorSession session = new();
        if (session.MissingRoms(PetEmulatorSession.SuperPet6809ProfileId).Count > 0)
        {
            Skip = "No Waterloo ROMs in roms/superpet.";
        }
    }
}

/// <summary>Also needs the Waterloo language disk from the local collection.</summary>
public sealed class SuperPetDiskFactAttribute : SuperPetFactAttribute
{
    public const string LanguageDisk = @"E:\emulators\personal-004\roms\pet\test-disks\superpet\SuperPET_WCS-97009.d80";

    public SuperPetDiskFactAttribute()
    {
        if (!File.Exists(LanguageDisk))
        {
            Skip ??= $"No language disk at {LanguageDisk}.";
        }
    }
}

public sealed class PetViewModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pet").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly List<IDisposable> _owned = [];

    public void Dispose()
    {
        _owned.ForEach(item => item.Dispose());
        Directory.Delete(_folder, recursive: true);
    }

    private PetViewModel Create(PetEmulatorSession session)
    {
        PetViewModel vm = new(session, _settings, new StubLocalizationService());
        _owned.Add(vm);
        _owned.Add(session);
        _ = vm.Start();
        return vm;
    }

    [Fact]
    public void MissingRomConfigurationIsRefused()
    {
        PetViewModel vm = Create(new PetEmulatorSession(_ => null));
        var active = vm.ActiveConfiguration;
        Assert.False(vm.RomSets.Check("superpet-sp9000", "waterloo")!.IsAvailable);
        Assert.Contains("waterloo", vm.RomSets.Check("superpet-sp9000", "waterloo")!.Missing);
        Assert.True(vm.SetConfiguration(PetConfigurations.ForProfile("superpet-6502")));
        Assert.True(vm.Reset());
        Assert.NotNull(vm.ConfigurationRefusal);
        Assert.Same(active, vm.ActiveConfiguration);
    }

    [PetRomFact]
    public void ConfigurationAppliesBoardAndRamOnReset()
    {
        PetEmulatorSession session = new();
        PetViewModel vm = Create(session);
        Assert.True(vm.SetConfiguration(PetConfigurations.ForProfile(PetModel.Pet4016.Key)));
        Assert.True(vm.Reset());
        Assert.Equal(PetModel.Pet4016.Key, session.SelectedProfileId);
        Assert.Equal(16, vm.ActiveConfiguration!.RamKb);
    }

    private static void Run(PetViewModel vm, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            vm.StepSingleFrame();
        }
    }

    private static void Type(PetViewModel vm, string text, int frames = 100)
    {
        Assert.True(vm.SendText(text));
        Run(vm, frames + (text.Length * 8));
    }

    private static string Screen(PetViewModel vm) => vm.GetStatus().ScreenText!;

    private static void AssertScreen(PetViewModel vm, string expected) =>
        Assert.True(Screen(vm).Contains(expected, StringComparison.Ordinal), $"Missing '{expected}' on:\n{Screen(vm)}");

    private PetViewModel Booted(string? profile = null)
    {
        PetViewModel vm = Create(new PetEmulatorSession());
        if (profile is not null)
        {
            Assert.True(vm.SelectProfile(profile));
        }

        Run(vm, 200);
        return vm;
    }

    private string PathOf(string name) => Path.Combine(_folder, name);

    [Fact]
    public void WithoutRoms_ShouldSayWhatIsMissingAndStayHarmless()
    {
        PetViewModel vm = Create(new PetEmulatorSession(_ => null));

        Assert.StartsWith("Pet_RomMissingFormat", vm.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("pet-4032-kernal.bin", vm.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("pet-characters-2.bin", vm.StatusMessage, StringComparison.Ordinal);
        Run(vm, 3);
        Assert.False(vm.SendText("x"));
        Assert.Empty(vm.ReadRegisters());
        Assert.False(((IEmulatorStateController)vm).QuickSave());
        Assert.False(vm.SelectProfile("pet-8000-32k"));
    }

    [Fact]
    public void HasNoCartridgeSlotOrControlPorts_AndOffersEveryModel()
    {
        PetViewModel vm = Create(new PetEmulatorSession(_ => null));

        Assert.IsNotAssignableFrom<IEmulatorCartridgeController>(vm);
        Assert.IsNotAssignableFrom<IEmulatorJoystickController>(vm);
        Assert.Equal(["pet-2001-8k", "pet-2001-16k", "pet-2001-32k", "pet-4000-16k", "pet-4000-32k", "pet-8000-32k", "pet-8000-96k", "superpet-6809", "superpet-6502"], vm.AvailableProfileIds);
        Assert.Equal(["printer-mps801", "printer-mps803", "disk-write"], vm.Expansions.Select(e => e.Id));
        Assert.Equal(".petstate", vm.StateFileExtension);
    }

    [Fact]
    public void KeysThePetDoesNotHave_StayWithTheHost()
    {
        PetViewModel vm = Create(new PetEmulatorSession(_ => null));

        foreach (Key key in new[] { Key.Tab, Key.PageDown, Key.PageUp, Key.F1, Key.F5 })
        {
            Assert.False(vm.HandleKeyDown(key, ModifierKeys.None), key.ToString());
        }

        Assert.True(vm.HandleKeyDown(Key.Home, ModifierKeys.None));
        Assert.False(vm.HandleKeyDown(Key.Home, ModifierKeys.Control));
    }

    [PetRomFact]
    public void EveryModelBoots_AndRunsATypedCommand()
    {
        PetEmulatorSession session = new();
        PetViewModel vm = Create(session);
        foreach ((string profile, string free, int fps) in new[]
        {
            ("pet-2001-8k", "7167 BYTES FREE", 60),
            ("pet-2001-16k", "15359 BYTES FREE", 60),
            ("pet-2001-32k", "31743 BYTES FREE", 60),
            ("pet-4000-16k", "15359 BYTES FREE", 50),
            ("pet-4000-32k", "31743 BYTES FREE", 50),
            ("pet-8000-32k", "31743 BYTES FREE", 50),
            ("pet-8000-96k", "31743 BYTES FREE", 50),
        })
        {
            Assert.True(vm.SelectProfile(profile), profile);
            vm.Reset();
            Run(vm, 250);
            AssertScreen(vm, free);

            Type(vm, "PRINT 6*7\r");

            AssertScreen(vm, " 42");
            Assert.Equal(fps, session.FramesPerSecond);
        }
    }

    [PetRomFact]
    public void NamedKeysAndFormFeed_Work_AndCtrlIsRefusedInsteadOfBlockingTheQueue()
    {
        PetViewModel vm = Booted();

        Assert.False(vm.SendText("{CTRL+3}"));
        Type(vm, "\f", 10);
        Assert.DoesNotContain("READY.", Screen(vm), StringComparison.Ordinal);
        Type(vm, "AB{DEL}C", 10);
        AssertScreen(vm, "AC");
        Type(vm, "{CLR}", 10);
        Assert.DoesNotContain("AC", Screen(vm), StringComparison.Ordinal);
    }

    [PetRomFact]
    public void DiskIsWrittenOnlyWhenAllowed_AndDirectoryListsTheFile()
    {
        PetViewModel vm = Booted("pet-8000-32k");
        string disk = PathOf("blank.d64");
        D64Image.CreateBlank(35, "TEST").Save(disk);
        byte[] blank = File.ReadAllBytes(disk);

        Assert.True(vm.InsertDisk(disk));
        Type(vm, "10 PRINT\"DISK OK\"\rDSAVE\"PROG\"\r", 200);
        Assert.Equal(blank, File.ReadAllBytes(disk));

        Assert.True(vm.SetExpansionAttached("disk-write", true));
        Type(vm, "DSAVE\"PROG\"\r", 200);
        Assert.NotEqual(blank, File.ReadAllBytes(disk));

        Type(vm, "NEW\r\fDLOAD\"PROG\"\r", 200);
        Type(vm, "RUN\r", 100);
        AssertScreen(vm, "DISK OK");
        Type(vm, "\fDIRECTORY\r", 200);
        AssertScreen(vm, "PROG");
        AssertScreen(vm, "BLOCKS FREE");
    }

    [PetRomFact]
    public void APrgFileLoadsAsAOneFileDisk()
    {
        PetViewModel vm = Booted();
        string program = PathOf("hello.prg");
        // 10 PRINT"HI" as BASIC 4 tokens, loaded at $0401.
        File.WriteAllBytes(program, [0x01, 0x04, 0x0B, 0x04, 0x0A, 0x00, 0x99, 0x22, 0x48, 0x49, 0x22, 0x00, 0x00, 0x00]);

        Assert.True(vm.InsertDisk(program));
        Type(vm, "LOAD\"*\",8\r", 200);
        Type(vm, "RUN\r");

        AssertScreen(vm, "HI");
    }

    [PetRomFact]
    public void StateRoundTripsAcrossAnotherModel()
    {
        PetViewModel vm = Booted("pet-8000-32k");
        Type(vm, "A=123\r");
        Assert.True(vm.SaveStateToFile(PathOf("a.petstate")));

        Assert.True(vm.SelectProfile("pet-2001-8k"));
        Assert.True(vm.LoadStateFromFile(PathOf("a.petstate")));
        Type(vm, "PRINT A+1\r");

        Assert.Equal("pet-8000-32k", vm.SelectedProfileId);
        AssertScreen(vm, "124");
    }

    [PetRomFact]
    public void BrokenStateIsRefused_AndTheMachineKeepsRunning()
    {
        PetViewModel vm = Booted();
        File.WriteAllText(PathOf("bad.petstate"), "{\"Version\":1,\"ProfileId\":\"pet-4032\",\"TotalCycles\":0,\"Sections\":{}}");

        Assert.False(vm.LoadStateFromFile(PathOf("bad.petstate")));

        AssertScreen(vm, "READY.");
    }

    [PetRomFact]
    public void NewTapeIsWritable_AndAnExistingOneIsProtected()
    {
        PetViewModel vm = Booted();
        string tape = PathOf("new.tap");

        Assert.True(vm.LoadTape(tape));
        Assert.True(vm.TapeControl("record"));
        Assert.True(vm.TapeControl("eject"));
        Assert.True(vm.LoadTape(tape));
        Assert.False(vm.TapeControl("record"));
        Assert.Equal("Cbm_TapeProtected", vm.StatusMessage);
    }

    [PetRomFact]
    public void ClassicCb2PokesAreRecordedToWav()
    {
        PetViewModel vm = Booted();
        string wav = PathOf("beep.wav");
        PetEmulatorSession session = (PetEmulatorSession)_owned.Find(item => item is PetEmulatorSession)!;
        Type(vm, "POKE59467,16:POKE59466,15:POKE59464,100\r");

        Assert.True(vm.StartWavRecording(wav));
        short[] buffer = new short[882];
        for (int i = 0; i < 50; i++)
        {
            vm.StepSingleFrame();
            _ = session.ReadAudioSamples(buffer);
        }

        Assert.Equal(wav, vm.StopWavRecording());
        byte[] bytes = File.ReadAllBytes(wav);
        Assert.True(bytes.Length > 44 + 40_000);
        Assert.Contains(bytes.Skip(44), value => value != 0);
    }

    [Fact]
    public void SuperPetWithoutItsRoms_IsRefused_AndTheOtherModelsKeepWorking()
    {
        PetViewModel vm = Create(new PetEmulatorSession(file =>
            file.StartsWith("pet-", StringComparison.Ordinal) ? PathOf("none") : null));

        Assert.False(vm.SelectProfile("superpet-6809"));
        Assert.Contains(PetEmulatorSession.WaterlooRomFile, vm.StatusMessage, StringComparison.Ordinal);
    }

    [SuperPetFact]
    public void SuperPet6809_ShowsTheWaterlooMenuAsText_WithItsOwnDebugger()
    {
        PetEmulatorSession session = new();
        PetViewModel vm = Create(session);
        Assert.True(vm.SelectProfile("superpet-6809"));
        Run(vm, 300);

        AssertScreen(vm, "Waterloo microSystems");
        Assert.Equal("Motorola 6809", vm.CpuArchitecture);
        Assert.Equal("Pet_Debug6809", vm.DebuggerButtonText);
        Assert.Contains(vm.ReadRegisters(), register => register.Name == "DP");
        Assert.Contains("S=", session.FormatRegisters(vm.ReadRegisters()), StringComparison.Ordinal);
        Assert.StartsWith("  $E000  ", vm.DisassembleAt(0xE000, 2), StringComparison.Ordinal);
        vm.StepInstruction();

        Assert.True(vm.SaveStateToFile(PathOf("super.petstate")));
        Assert.True(vm.SelectProfile("pet-4000-32k"));
        Assert.Equal("MOS 6502", vm.CpuArchitecture);
        Assert.True(vm.LoadStateFromFile(PathOf("super.petstate")));
        Run(vm, 20);
        Assert.Equal("superpet-6809", vm.SelectedProfileId);
        AssertScreen(vm, "Waterloo microSystems");
    }

    [SuperPetFact]
    public void SuperPet6502_BootsCommodoreBasic()
    {
        PetViewModel vm = Booted("superpet-6502");
        Run(vm, 100);

        AssertScreen(vm, "READY.");
        Assert.Equal("MOS 6502", vm.CpuArchitecture);
        Type(vm, "PRINT 6*7\r");
        AssertScreen(vm, " 42");
    }

    [SuperPetDiskFact]
    public void MicroApl_TakesUnicodeSymbols_ShowsThem_AndKeepsTheCursorKeys()
    {
        PetViewModel vm = Booted("superpet-6809");
        string disk = PathOf("lang.d80");
        File.Copy(SuperPetDiskFactAttribute.LanguageDisk, disk);
        Assert.True(vm.InsertDisk(disk));
        Run(vm, 100);
        Type(vm, "apl\r", 4_500);
        AssertScreen(vm, "CLEAR WS");

        Type(vm, "+/⍳4\r");

        AssertScreen(vm, "+/⍳4");
        AssertScreen(vm, "10");
        Assert.True(vm.HandleKeyDown(Key.Left, ModifierKeys.None));
        Assert.False(vm.HandleKeyDown(Key.Left, ModifierKeys.Control));
    }

    [Fact]
    public void ModuleRegistersTheViewModelAsARuntimeController()
    {
        PetModule module = new();
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService>(_settings);
        services.AddSingleton<ILocalizationService>(new StubLocalizationService());
        module.RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.IsType<PetViewModel>(Assert.Single(provider.GetServices<IEmulatorRuntimeController>()));
        Assert.Equal("pet", module.Id);
        Assert.Equal(69, module.Order);
        Assert.Equal(typeof(PetViewModel), Assert.Single(module.GetNavigationItems()).ViewModelType);
    }
}
