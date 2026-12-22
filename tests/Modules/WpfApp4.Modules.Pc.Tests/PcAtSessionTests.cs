using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Pc.Tests.Stubs;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>The IBM PC/AT 5170 profile: its 64 KiB BIOS, the 8042 keyboard, the floppies and the WD1003 hard disk.</summary>
public sealed class PcAtSessionTests : IDisposable
{
    internal const string AtProfile = "pc5170-ega";
    private const int AtClockHz = 6_000_000;

    // Polls the 8042 status (64h, bit 0), reads the scan code (60h) and stores it at 0500h, forever.
    private static readonly byte[] ReadKeyboard = [0xE4, 0x64, 0xA8, 0x01, 0x74, 0xFA, 0xE4, 0x60, 0xA2, 0x00, 0x05, 0xEB, 0xF3];

    private readonly string _folder = Directory.CreateTempSubdirectory("pc-at").FullName;
    private readonly List<PcEmulatorSession> _sessions = [];

    public void Dispose()
    {
        foreach (PcEmulatorSession session in _sessions)
        {
            session.Dispose();
        }

        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>A session on the AT profile whose BIOS is <paramref name="program"/> (or no BIOS when <paramref name="withBios"/> is false).</summary>
    private PcEmulatorSession AtSession(byte[] program, bool withBios = true)
    {
        string bios = Path.Combine(_folder, $"at-{Guid.NewGuid():N}.rom");
        File.WriteAllBytes(bios, AtBios(program));
        PcEmulatorSession session = new(name => withBios && name == PcEmulatorSession.AtBiosFile ? bios : null);
        _sessions.Add(session);
        Assert.True(session.SelectProfile(AtProfile));
        return session;
    }

    /// <summary>64 KiB BIOS: the program at F000:E000 and the reset jump at FFFF0h.</summary>
    private static byte[] AtBios(byte[] program)
    {
        byte[] bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        program.CopyTo(bios, 0xE000);
        byte[] resetVector = [0xEA, 0x00, 0xE0, 0x00, 0xF0]; // JMP FAR F000:E000
        resetVector.CopyTo(bios, 0xFFF0);
        return bios;
    }

    private string NewFile(string name, int length)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, new byte[length]);
        return path;
    }

    [Fact]
    public void Profiles_IncludeTheAtWithItsEgaCard()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard, withBios: false);

        Assert.Contains(session.Profiles, p => p.Id == AtProfile);
        Assert.Equal(AtProfile, session.SelectedProfileId);
        Assert.True(session.IsAt);
        Assert.False(session.IsMonochrome);
        Assert.Equal(AtClockHz, session.ClockHz);
        Assert.Equal("Intel 80286", session.CpuArchitecture);

        Assert.True(session.SelectProfile("pc5150-cga"));
        Assert.False(session.IsAt);
        Assert.Equal(4_772_727, session.ClockHz);
    }

    [Fact]
    public void Bios_IsTheSixtyFourKibImage_AndNoMachineStartsWithout()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard, withBios: false);

        Assert.False(session.HasBios);
        Assert.Equal($"{PcEmulatorSession.AtRomFolder}/{PcEmulatorSession.AtBiosFile}", session.BiosLocation);
        Assert.False(session.StepFrame());
    }

    [Fact]
    public void Bios_OfTheXtSize_IsNotAcceptedForTheAt()
    {
        string bios = NewFile("xt-sized.rom", 0x2000);
        PcEmulatorSession session = new(name => name == PcEmulatorSession.AtBiosFile ? bios : null);
        _sessions.Add(session);
        Assert.True(session.SelectProfile(AtProfile));

        Assert.False(session.HasBios);
    }

    [Fact]
    public void Atlas286_IsOptInAndNeverFallsBackToTheIbmBios()
    {
        string bios = NewFile("atlas.rom", 0x10000);
        PcEmulatorSession session = new(name => name == PcEmulatorSession.Atlas286BiosFile ? bios : null);
        _sessions.Add(session);
        Assert.True(session.SelectProfile(AtProfile));
        Assert.False(session.HasBios);
        var config = session.Configuration with { Parameters = new Dictionary<string, string> { ["bios"] = PcBoards.Atlas286Bios } };
        Assert.True(session.SetConfiguration(config));
        Assert.Equal(PcEmulatorSession.Atlas286BiosFile, session.BiosFileName);
        Assert.True(session.HasBios);
    }

    [Fact]
    public void Keyboard_F1_ReachesPort60hThroughTheController()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard);
        session.PowerCycle();
        for (int i = 0; i < 4; i++) _ = session.StepFrame();

        Assert.True(session.SetKey(0x3B, down: true)); // F1 in set 1; the AT sends set 2 (05h)
        for (int i = 0; i < 4; i++) _ = session.StepFrame();

        Assert.Equal(0x05, session.ReadMemory(0x0500, 1)[0]);
    }

    [Fact]
    public void TypeText_IsAcceptedByTheAtKeyboard()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard);

        Assert.True(session.TypeText("DIR"));
    }

    [Fact]
    public void Floppies_TakeA12MbAndA144MbImage()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard);
        session.PowerCycle();
        string small = NewFile("boot12.img", 1_228_800);
        string large = NewFile("boot144.img", 1_474_560);

        Assert.True(session.InsertDisk(small, 0));
        Assert.True(session.InsertDisk(large, 1));
        Assert.Equal(Path.GetFullPath(small), session.FloppyPath(0));
        Assert.Equal(Path.GetFullPath(large), session.FloppyPath(1));
        Assert.True(session.EjectDisk(1));
        Assert.Null(session.FloppyPath(1));
    }

    [Fact]
    public void HardDisk_IsOnTheBoard_WithoutAnyCard()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard);
        session.PowerCycle();
        string image = NewFile("at-dos.img", 2064384); // 4 cylinders of 16 heads x 63 sectors

        Assert.False(session.HasXtIde);
        Assert.True(session.InsertHardDisk(image, writable: true));
        EmulatorHardDisk? disk = session.DescribeHardDisk();
        Assert.NotNull(disk);
        Assert.Equal("at-dos.img", disk.ImageName);
        Assert.Contains(((IMediaHolder)session).MediaInUse, use => use.Slot == PcEmulatorSession.HardDiskSlot);
    }

    [Fact]
    public void SaveState_RestoresCpuRamCmosWdAndPendingCascadeInterrupt()
    {
        byte[] program =
        [
            0xB0, 0xA5, 0xA2, 0x00, 0x05,             // RAM 0500h = A5h
            0xB0, 0x0B, 0xE6, 0x70, 0xB0, 0x42, 0xE6, 0x71, // CMOS register B
            0xBA, 0xF3, 0x01, 0xB0, 0x22, 0xEE,       // WD sector number
            0xBA, 0xF7, 0x01, 0xB0, 0xEF, 0xEE,       // unsupported command raises IRQ14
            0xB0, 0x5A, 0xA2, 0x00, 0x05,             // change RAM
            0xB0, 0x0B, 0xE6, 0x70, 0xB0, 0x46, 0xE6, 0x71, // change CMOS
            0xBA, 0xF3, 0x01, 0xB0, 0x33, 0xEE,       // change WD sector number
            0xEB, 0xFE
        ];
        PcEmulatorSession session = AtSession(program);
        session.PowerCycle();
        string disk = NewFile("state-at.img", 4 * 17 * 512);
        Assert.True(session.InsertHardDisk(disk, writable: false));
        for (int i = 0; i < 13; i++) session.StepInstruction(); // reset jump and initial setup

        byte[] bytes = session.SaveState();
        PcSaveState saved = PcSaveState.Deserialize(bytes);
        AtBusSaveState at = Assert.IsType<AtBusSaveState>(saved.AtBus);
        Assert.Equal(PcSaveState.AtVersion, saved.Version);
        Assert.Null(saved.Bus);
        Assert.Equal(0xA5, session.ReadMemory(0x0500, 1)[0]);
        Assert.Equal(0x42, at.Cmos.Ram[0x0B]);
        Assert.Equal(0x22, at.HardDiskController.SectorNumber);
        Assert.Equal(0x04, at.HardDiskController.Error);
        Assert.Equal(0x40, at.Pic.Slave.Request & 0x40);
        Assert.Equal(0x04, at.Pic.Master.Request & 0x04);

        for (int i = 0; i < 9; i++) session.StepInstruction();
        PcSaveState changed = PcSaveState.Deserialize(session.SaveState());
        Assert.Equal(0x5A, session.ReadMemory(0x0500, 1)[0]);
        Assert.Equal(0x46, changed.AtBus!.Cmos.Ram[0x0B]);
        Assert.Equal(0x33, changed.AtBus.HardDiskController.SectorNumber);

        session.LoadState(bytes);
        PcSaveState restored = PcSaveState.Deserialize(session.SaveState());
        Assert.Equal(saved.TotalCycles, session.TotalCycles);
        Assert.Equal(saved.Cpu.State, restored.Cpu.State);
        Assert.Equal(0xA5, session.ReadMemory(0x0500, 1)[0]);
        Assert.Equal(0x42, restored.AtBus!.Cmos.Ram[0x0B]);
        Assert.Equal(0x22, restored.AtBus.HardDiskController.SectorNumber);
        Assert.Equal(at.Pic.Slave.Request, restored.AtBus.Pic.Slave.Request);
        Assert.Equal(at.Pic.Master.Request, restored.AtBus.Pic.Master.Request);
    }

    [Fact]
    public void SaveState_With80287_RestoresPendingOperation()
    {
        PcEmulatorSession session = AtSession([0xDB, 0xE4, 0xD9, 0xE8, 0xD9, 0xE8, 0xF4]);
        Assert.True(session.SetConfiguration(session.Configuration with
        {
            Components = [.. session.Configuration.Components, new("coprocessor")],
        }));
        session.PowerCycle();
        for (int i = 0; i < 3; i++) session.StepInstruction();
        byte[] bytes = session.SaveState();
        PcSaveState saved = PcSaveState.Deserialize(bytes);
        Assert.NotNull(saved.AtBus!.Fpu);
        Assert.True(saved.AtBus.Fpu.ProtectedEnvironment);
        Assert.True(saved.AtBus.Fpu.Core.BusyCycles > 0);
        Assert.Equal(1.0, saved.AtBus.Fpu.Core.State.Stack[7]);
        session.StepInstruction();
        session.LoadState(bytes);
        PcSaveState restored = PcSaveState.Deserialize(session.SaveState());
        Assert.Equal(saved.TotalCycles, session.TotalCycles);
        Assert.Equal(saved.AtBus.Fpu.Core.BusyCycles, restored.AtBus!.Fpu!.Core.BusyCycles);
        Assert.Equal(saved.AtBus.Fpu.Core.State.Stack, restored.AtBus.Fpu.Core.State.Stack);
        Assert.True(restored.AtBus.Fpu.ProtectedEnvironment);
    }

    [Fact]
    public void SaveState_WithVga_RestoresPendingDacWrite()
    {
        byte[] program =
        [
            0xBA, 0xC8, 0x03, 0xB0, 0x11, 0xEE, // DAC write index
            0x42, 0xB0, 0x12, 0xEE, 0xB0, 0x23, 0xEE, // first two components
            0xB0, 0x34, 0xEE, 0xB0, 0x05, 0xEE, 0xEB, 0xFE
        ];
        string bios = Path.Combine(_folder, "vga-at.rom");
        string rom = Path.Combine(_folder, "vga-option.rom");
        File.WriteAllBytes(bios, AtBios(program));
        byte[] videoRom = new byte[512];
        videoRom[0] = 0x55;
        videoRom[1] = 0xAA;
        File.WriteAllBytes(rom, videoRom);
        PcEmulatorSession session = new(name => name == PcEmulatorSession.AtBiosFile ? bios
            : name == PcEmulatorSession.VgaOptionRomFile ? rom : null);
        _sessions.Add(session);
        Assert.True(session.SelectProfile("pc5170-vga"));
        session.PowerCycle();
        for (int i = 0; i < 9; i++) session.StepInstruction();
        byte[] bytes = session.SaveState();
        PcSaveState saved = PcSaveState.Deserialize(bytes);
        Assert.NotNull(saved.AtBus!.Vga);
        Assert.Null(saved.AtBus.Ega);
        Assert.Equal(2, saved.AtBus.Vga.DacComponent);

        for (int i = 0; i < 3; i++) session.StepInstruction();
        session.LoadState(bytes);
        PcSaveState restored = PcSaveState.Deserialize(session.SaveState());
        Assert.Equal(saved.TotalCycles, session.TotalCycles);
        Assert.Equal(saved.AtBus.Vga.DacComponent, restored.AtBus!.Vga!.DacComponent);
        Assert.Equal(saved.AtBus.Vga.Dac, restored.AtBus.Vga.Dac);
    }

    [Fact]
    public void AtBus_WithSerialPortOrLpt_SavesState()
    {
        AtBus serial = new(profile: "pc5170-ega", bios: new byte[0x10000], com1: true);
        Assert.True(serial.SaveStateSupported);
        Assert.NotNull(serial.CaptureState().Serial?.Com1);

        AtBus lpt = new(profile: "pc5170-ega", bios: new byte[0x10000], lpt1: true);
        Assert.True(lpt.SaveStateSupported);
        Assert.NotNull(lpt.CaptureState().Lpt1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveState_RestoresAudioCardRegisters(bool soundBlaster)
    {
        PcEmulatorSession session = AtSession([
            0xBA, 0x88, 0x03, 0xB0, 0x02, 0xEE, 0x42, 0xB0, 0xFF, 0xEE,
            0x4A, 0xB0, 0x04, 0xEE, 0x42, 0xB0, 0x01, 0xEE, 0xEB, 0xFE
        ]);
        Assert.True(soundBlaster ? session.SetSoundBlaster(true) : session.SetAdLib(true));
        session.PowerCycle();
        for (int i = 0; i < 8; i++) session.StepInstruction();
        byte[] bytes = session.SaveState();
        PcSaveState saved = PcSaveState.Deserialize(bytes);
        Assert.Equal(PcSaveState.AtVersion, saved.Version);
        Assert.Equal(soundBlaster, saved.AtBus!.SoundBlaster is not null);
        Assert.Equal(!soundBlaster, saved.AtBus.AdLib is not null);
        for (int i = 0; i < 5; i++) session.StepInstruction();
        session.LoadState(bytes);
        PcSaveState restored = PcSaveState.Deserialize(session.SaveState());
        Assert.Equal(saved.TotalCycles, restored.TotalCycles);
        Assert.Equal(saved.AtBus.AdLib?.Registers ?? saved.AtBus.SoundBlaster!.Opl2.Registers,
            restored.AtBus!.AdLib?.Registers ?? restored.AtBus.SoundBlaster!.Opl2.Registers);
    }

    [Fact]
    public void ViewModel_OffersTheAtOnlyItsOwnParts()
    {
        PcEmulatorSession session = new(_ => null);
        _sessions.Add(session);
        using PcViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService(), profileMedia: new PcProfileMediaStore(Path.Combine(_folder, "pc-profile-media.json")));
        Assert.True(vm.SelectProfile(AtProfile));
        Assert.True(vm.IsAt);

        Assert.False(vm.Expansions.Single(e => e.Id == "hdc").IsAvailable);
        Assert.False(vm.Expansions.Single(e => e.Id == "com1").IsAvailable);
        Assert.False(vm.SetExpansionAttached("com1", true));
        Assert.True(vm.Expansions.Single(e => e.Id == "drive-a-write").IsAvailable);
        Assert.True(vm.Expansions.Single(e => e.Id == "adlib").IsAvailable);
    }

    /// <summary>
    /// Prawdziwy BIOS AT z lokalnego roms/ (nie ma go w repo). Bez ROM-u EGA BIOS zgłasza 162/401 i czeka na F1 (RESUME):
    /// tu sprawdzamy ścieżkę klawiatury sesji (SetKey, make i break), a nie tylko sam BIOS.
    /// </summary>
    [Fact]
    public void Keyboard_F1_AtTheBiosResumeScreen_ReachesRomBasic()
    {
        string? bios = FindLocalRom(Path.Combine("ibm-pc-at-5170", PcEmulatorSession.AtBiosFile));
        if (bios is null)
        {
            return; // pominięte: brak lokalnego BIOS-u AT
        }

        PcEmulatorSession session = new(name => name == PcEmulatorSession.AtBiosFile ? bios : null, _folder);
        _sessions.Add(session);
        Assert.True(session.SelectProfile(AtProfile));
        session.PowerCycle();

        Assert.True(StepUntil(session, () => session.ReadScreenText().Contains("RESUME", StringComparison.Ordinal), 2_000),
            $"BIOS nie doszedł do RESUME. Ekran: [{session.ReadScreenText().Trim()}]");
        Assert.True(session.SetKey(0x3B, down: true)); // F1: make
        for (int i = 0; i < 6; i++) _ = session.StepFrame();
        Assert.True(session.SetKey(0x3B, down: false)); // F1: break
        Assert.True(StepUntil(session, () => session.ReadScreenText().Contains("Personal Computer Basic", StringComparison.Ordinal), 800),
            $"F1 nie dotarł do BIOS-u. Ekran: [{session.ReadScreenText().Trim()}]");
    }

    /// <summary>Z ROM-em EGA (roms/ibm-ega) BIOS AT kończy POST bez 162/401/1780 i wchodzi w ROM BASIC.</summary>
    [Fact]
    public void AtWithEgaOptionRom_BootsToRomBasicWithoutSetupErrors()
    {
        string? bios = FindLocalRom(Path.Combine("ibm-pc-at-5170", PcEmulatorSession.AtBiosFile));
        string? ega = FindLocalRom(Path.Combine("ibm-ega", PcEmulatorSession.EgaOptionRomFile));
        if (bios is null || ega is null)
        {
            return; // pominięte: brak lokalnych ROM-ów
        }

        PcEmulatorSession session = new(name => name == PcEmulatorSession.AtBiosFile ? bios : name == PcEmulatorSession.EgaOptionRomFile ? ega : null, _folder);
        _sessions.Add(session);
        Assert.True(session.SelectProfile(AtProfile));
        session.PowerCycle();

        Assert.True(StepUntil(session, () => session.ReadScreenText().Contains("Personal Computer Basic", StringComparison.Ordinal), 2_000),
            $"ROM BASIC nie wystartował. Ekran: [{session.ReadScreenText().Trim()}]");
        string screen = session.ReadScreenText();
        Assert.DoesNotContain("401", screen, StringComparison.Ordinal);
        Assert.DoesNotContain("162", screen, StringComparison.Ordinal);
        Assert.DoesNotContain("1780", screen, StringComparison.Ordinal);
    }

    /// <summary>send_text na ROM BASIC AT: znaki z TypeText muszą wpisać się w BASIC-u i dać wynik (nie tylko F1 z SetKey).</summary>
    [Fact]
    public void TypeText_AtRomBasic_EchoesAndRunsPrint()
    {
        string? bios = FindLocalRom(Path.Combine("ibm-pc-at-5170", PcEmulatorSession.AtBiosFile));
        string? ega = FindLocalRom(Path.Combine("ibm-ega", PcEmulatorSession.EgaOptionRomFile));
        if (bios is null || ega is null)
        {
            return; // pominięte: brak lokalnych ROM-ów
        }

        PcEmulatorSession session = new(name => name == PcEmulatorSession.AtBiosFile ? bios : name == PcEmulatorSession.EgaOptionRomFile ? ega : null, _folder);
        _sessions.Add(session);
        Assert.True(session.SelectProfile(AtProfile));
        session.PowerCycle();
        Assert.True(StepUntil(session, () => session.ReadScreenText().Contains("Personal Computer Basic", StringComparison.Ordinal), 2_000),
            $"ROM BASIC nie wystartował. Ekran: [{session.ReadScreenText().Trim()}]");
        for (int i = 0; i < 100; i++) _ = session.StepFrame();

        Assert.True(session.TypeText("PRINT 6*7\r"));
        Assert.True(StepUntil(session, () => session.ReadScreenText().Contains("PRINT 6*7", StringComparison.Ordinal), 600),
            $"Tekst nie pojawił się na ekranie. Ekran: [{session.ReadScreenText().Trim()}]");
        Assert.True(StepUntil(session, () => session.ReadScreenText().Contains("42", StringComparison.Ordinal), 1_500),
            $"PRINT 6*7 nie dał 42. Ekran: [{session.ReadScreenText().Trim()}]");
    }

    /// <summary>Pierwsze uruchomienie kopii AT montuje pierwszy .img z katalogu jako dysk C:; drugi raz (i przy już podpiętym dysku) nic nie robi.</summary>
    [Fact]
    public void MountDefaultHardDisk_MountsTheFirstImageOnce_AndLeavesAChosenDiskAlone()
    {
        string library = Directory.CreateDirectory(Path.Combine(_folder, "ibm-pc-at-5170")).FullName;
        File.WriteAllBytes(Path.Combine(library, "b-second.img"), new byte[35651584]);
        File.WriteAllBytes(Path.Combine(library, "a-first.img"), new byte[35651584]);
        PcEmulatorSession session = AtSession(ReadKeyboard);

        Assert.True(session.MountDefaultHardDisk(library));
        Assert.EndsWith("a-first.img", session.HardDiskPath, StringComparison.Ordinal);
        Assert.True(session.IsHardDiskWritable);

        // Obraz już podpięty (np. wybrany przez użytkownika): nie zamieniany.
        Assert.False(session.MountDefaultHardDisk(library));
        Assert.EndsWith("a-first.img", session.HardDiskPath, StringComparison.Ordinal);
    }

    /// <summary>
    /// Obraz zajęty w innej maszynie: przy zapisywalnym uchwycie pomijany z komunikatem w LastError; przy tylko-do-odczytu
    /// montowany jako tylko-do-odczytu. Brak katalogu lub obrazów = bez zmian.
    /// </summary>
    [Fact]
    public void MountDefaultHardDisk_SkipsWhenWritableElsewhere_AndMountsReadOnlyWhenReadOnlyElsewhere()
    {
        string library = Directory.CreateDirectory(Path.Combine(_folder, "lib-shared")).FullName;
        string image = Path.Combine(library, "shared.img");
        File.WriteAllBytes(image, new byte[35651584]);
        PcEmulatorSession writer = AtSession(ReadKeyboard);
        PcEmulatorSession second = AtSession(ReadKeyboard);
        PcEmulatorSession reader = AtSession(ReadKeyboard);

        Assert.True(writer.MountDefaultHardDisk(library));
        Assert.False(second.MountDefaultHardDisk(library));
        Assert.Equal(MediaInUseException.MessageKey, second.LastError);
        Assert.Null(second.HardDiskPath);

        Assert.True(writer.EjectHardDisk());
        Assert.True(reader.InsertHardDisk(image, writable: false));
        Assert.True(second.MountDefaultHardDisk(library));
        Assert.False(second.IsHardDiskWritable);

        Assert.False(AtSession(ReadKeyboard).MountDefaultHardDisk(Path.Combine(_folder, "missing")));
    }

    private static bool StepUntil(PcEmulatorSession session, Func<bool> condition, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++)
        {
            if (condition()) return true;
            _ = session.StepFrame();
        }

        return condition();
    }

    /// <summary>Szuka pliku w roms/ wyżej od katalogu testów (ROM-y są lokalne, nie w repozytorium).</summary>
    private static string? FindLocalRom(string relative)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", relative);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }
}
