using System.Text;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Machines.Pet;
using WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pet.Tests;

/// <summary>
/// Maszyna Commodore PET: mapa pamięci, klawiatura z tabeli EDIT ROM i rozruch do BASIC-a. Testy bootu wymagają lokalnych
/// ROM-ów (pomijane, gdy ich nie ma); testy mapy pamięci działają na ROM-ach syntetycznych.
/// </summary>
public sealed class PetMachineTests
{
    private const string RomDirectoryVariable = "PET_ROM_DIR";

    private static readonly PetRomSet? Roms2001_8 = Load("pet-2001-8");

    private static readonly PetRomSet? Roms2001_32 = Load("pet-2001-32");

    private static readonly PetRomSet? Roms4032 = Load("pet-4032");

    private static readonly PetRomSet? Roms8032 = Load("pet-8032");

    private static string NewDisk(params (string Name, byte[] Data)[] files)
    {
        var image = D64Image.CreateBlank(35, "PET TEST");
        foreach (var (name, data) in files) image.WriteFile(name, data);
        var path = Path.Combine(Path.GetTempPath(), $"pet-disk-{Guid.NewGuid():N}.d64");
        image.Save(path);
        return path;
    }

    private static IEnumerable<string> Names(IEnumerable<D64Image.Entry> entries) => entries.Select(entry => Encoding.ASCII.GetString(entry.Name));

    internal static string? RomDirectory()
    {
        if (Environment.GetEnvironmentVariable(RomDirectoryVariable) is { Length: > 0 } configured && Directory.Exists(configured))
        {
            var petDirectory = Path.Combine(configured, "pet");
            if (System.IO.File.Exists(Path.Combine(petDirectory, "pet-characters.bin"))) return petDirectory;
            return configured;
        }
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "roms");
            var petDirectory = Path.Combine(candidate, "pet");
            if (System.IO.File.Exists(Path.Combine(petDirectory, "pet-characters.bin"))) return petDirectory;
            if (System.IO.File.Exists(Path.Combine(candidate, "pet-characters.bin"))) return candidate;
            directory = directory.Parent;
        }
        return null;
    }

    internal static PetRomSet? Load(string model)
    {
        var directory = RomDirectory();
        if (directory is null) return null;
        string? File(params string[] names) => names.Select(name => Path.Combine(directory, name)).FirstOrDefault(System.IO.File.Exists);
        var basic = File($"{model}-basic.bin");
        var editor = File($"{model}-editor.bin");
        var kernal = File($"{model}-kernal.bin");
        var characters = File("pet-characters.bin", "chargen.bin");
        if (basic is null || editor is null || kernal is null || characters is null) return null;
        return new PetRomSet(System.IO.File.ReadAllBytes(basic), System.IO.File.ReadAllBytes(editor), System.IO.File.ReadAllBytes(kernal), System.IO.File.ReadAllBytes(characters));
    }

    internal static PetRomSet? Load(PetModel model)
    {
        var directory = RomDirectory();
        if (directory is null) return null;
        byte[]? Role(string role) => PetConfigurations.RomSet(model).Files.Single(file => file.Role == role).Paths
            .Select(path => Path.Combine(directory, Path.GetFileName(path))).Where(System.IO.File.Exists)
            .Select(System.IO.File.ReadAllBytes).FirstOrDefault();
        return Role("basic") is { } basic && Role("editor") is { } editor && Role("kernal") is { } kernal && Role("characters") is { } characters
            ? new(basic, editor, kernal, characters) : null;
    }

    /// <summary>Czeka na tekst na ekranie (symulacja do zadanego limitu cykli).</summary>
    private static string RunUntilScreen(PetMachineTestRig rig, string expected, long maxCycles = 20_000_000)
    {
        var screen = string.Empty;
        for (var chunk = 0; chunk < maxCycles / 100_000; chunk++)
        {
            rig.Run(100_000);
            screen = rig.ScreenText();
            if (screen.Contains(expected, StringComparison.Ordinal)) return screen;
        }
        return screen;
    }

    [Fact]
    public void MemoryMap_ShouldPlaceRomAndIoRegisters()
    {
        var roms = new PetRomSet(new byte[0x2000], new byte[0x800], new byte[0x1000], new byte[0x800]);
        var machine = PetMachine.Create(PetModel.Pet2001ThirtyTwo, roms!);
        var bus = (PetBus)machine.Machine.Bus;

        bus.Read(0xC000).Should().Be(0, "BASIC startuje pod C000h w 2001");
        bus.Read(0xE000).Should().Be(0, "EDIT ROM pod E000h");
        bus.Read(0xF000).Should().Be(0, "KERNAL pod F000h");
        bus.Read(0xF000 + 0xFFC).Should().Be(0);
        bus.Write(0x8000, 0x41);
        bus.Read(0x8000).Should().Be(0x41, "pamięć ekranu jest pod 8000h");
        bus.Write(0x0400, 0x5A);
        bus.Read(0x0400).Should().Be(0x5A, "RAM");
        bus.Read(0x9000).Should().Be(0xFF, "poza pamięcią ekranu i RAM-em nic nie odpowiada");
    }

    [Fact]
    public void Model4032_ShouldPlaceBasicAtB000()
    {
        var roms = new PetRomSet(new byte[0x3000], new byte[0x800], new byte[0x1000], new byte[0x800]);
        var machine = PetMachine.Create(PetModel.Pet4032, roms!);
        var bus = (PetBus)machine.Machine.Bus;

        bus.Read(0xB000).Should().Be(0);
        bus.Read(0xC000).Should().Be(0);
        bus.Read(0xD000).Should().Be(0);
        bus.Read(0xE800).Should().Be(0xFF, "BASIC 4 kończy się pod E000h");
    }

    [Fact]
    public void RomValidation_ShouldReportWrongSizes()
    {
        var roms = new PetRomSet(new byte[0x1000], new byte[0x800], new byte[0x1000], new byte[0x800]);
        roms.Validate(PetModel.Pet2001ThirtyTwo).Should().Contain("BASIC");
        roms.Validate(PetModel.Pet4032).Should().Contain("BASIC");
    }

    [PetRomFact]
    public void Keyboard_ShouldReadTheCharacterTableFromEditRom()
    {
        var keyboard = new PetKeyboard(Roms2001_32!.Editor.Span);

        Assert.Equal(80, keyboard.KeyTable.Count);
        keyboard.Find((byte)'A').Should().Be((4, 0), "A jest w wierszu 4, kolumnie 0 (tabela EDIT ROM)");
        keyboard.Find((byte)'Q').Should().Be((2, 0));
        keyboard.Find((byte)'1').Should().Be((6, 6));
        keyboard.Find(0x0D).Should().Be((6, 5), "RETURN");
        keyboard.Find(0x20).Should().Be((9, 2), "SPACJA");
        keyboard.Find((byte)'*').Should().Be((5, 7));
    }

    [PetRomFact]
    public void BusinessKeyboard_ShouldReadThe8032TableFromEditRom()
    {
        var keyboard = new PetKeyboard(Roms8032!.Editor.Span, businessKeyboard: true);

        Assert.Equal(80, keyboard.KeyTable.Count);
        keyboard.Find((byte)'A').Should().Be((3, 0));
        keyboard.Find((byte)'Q').Should().Be((5, 0));
        keyboard.Find(0x0D).Should().Be((3, 4), "RETURN");
        keyboard.Find(0x20).Should().Be((8, 2), "SPACJA");
        keyboard.Find(0x03).Should().Be((9, 4), "STOP");
        keyboard.Find(0x12).Should().Be((8, 0), "RVS");
        keyboard.Find(0x13).Should().Be((8, 4), "HOME");
        keyboard.Find(0x14).Should().Be((4, 7), "DELETE");
    }

    [PetRomFact]
    public void BusinessKeyboard_ShouldTranslateTextZeroToEditRomKey()
    {
        var keyboard = new PetKeyboard(Roms8032!.Editor.Span, businessKeyboard: true);
        var zero = keyboard.Find(0xB0);

        zero.Should().NotBeNull("EDIT ROM oznacza klawisz zero kodem PETSCII $B0");
        keyboard.TryEnqueueInput((byte)'0').Should().BeTrue();
        keyboard.Advance(1);
        keyboard.SelectRow((byte)zero!.Value.Row);

        keyboard.ReadColumns().Should().Be((byte)(0xFF & ~(1 << zero.Value.Column)));
    }

    [PetRomFact]
    public void BusinessKeyboard_ShouldTranslatePlusToShiftedSemicolonKey()
    {
        var keyboard = new PetKeyboard(Roms8032!.Editor.Span, businessKeyboard: true);
        var semicolon = keyboard.Find(0x3B);

        semicolon.Should().NotBeNull();
        keyboard.TryEnqueueInput((byte)'+').Should().BeTrue();
        keyboard.Advance(1);
        keyboard.SelectRow(6);
        Assert.Equal(0xFE, keyboard.ReadColumns()); // Shift is down first
        keyboard.Advance(40_000);
        keyboard.SelectRow((byte)semicolon!.Value.Row);
        keyboard.ReadColumns().Should().Be((byte)(0xFF & ~(1 << semicolon.Value.Column)));
        keyboard.SelectRow(6);
        keyboard.ReadColumns().Should().Be(0xFE, "the business keyboard shift key is row 6, column 0");
    }

    [Fact]
    public void Keyboard_ShouldScanSelectedRowWithActiveHighBits()
    {
        var roms = new PetRomSet(new byte[0x2000], new byte[0x800], new byte[0x1000], new byte[0x800]);
        var keyboard = new PetKeyboard(roms.Editor.Span);
        var bus = new PetBus(PetModel.Pet2001ThirtyTwo, roms, keyboard);

        bus.Write(0xE811, 0x00);                     // CRA: dostęp do DDRA
        bus.Write(0xE810, 0xFF);                     // DDRA = wszystkie bity wyjściowe (wybór wiersza)
        bus.Write(0xE811, 0x04);                     // CRA: dostęp do rejestru danych
        bus.Write(0xE813, 0x04);                     // CRB: port B jako wejście (DDRB = 0), odczyt danych
        bus.Write(0xE810, 4);                        // wybór wiersza 4 (A, D, G, J, L, 4, 6)
        bus.Read(0xE812).Should().Be(0xFF);
        keyboard.SetKey(4, 0, true);                 // A
        bus.Read(0xE812).Should().Be(0xFE);
        keyboard.SetKey(4, 0, false);
        bus.Read(0xE812).Should().Be(0xFF);
    }

    [PetRomFact]
    public void Boot2001_32_ShouldReachBasicReady()
    {
        var machine = PetMachine.Create(PetModel.Pet2001ThirtyTwo, Roms2001_32!);
        var rig = new PetMachineTestRig(machine);

        var screen = RunUntilScreen(rig, "READY");

        screen.Should().Contain("### COMMODORE BASIC ###");
        screen.Should().Contain("READY.");
    }

    [PetRomFact]
    public void Boot2001_32_ShouldRunBasicExpression()
    {
        var machine = PetMachine.Create(PetModel.Pet2001ThirtyTwo, Roms2001_32!);
        var rig = new PetMachineTestRig(machine);
        RunUntilScreen(rig, "READY");

        rig.Type("PRINT 6*7\r");
        var screen = RunUntilScreen(rig, " 42", 30_000_000);

        screen.Should().Contain(" 42");
    }

    [PetRomFact]
    public void Boot2001_8_ShouldReachBasicReady()
    {
        var machine = PetMachine.Create(PetModel.Pet2001Eight, Roms2001_8!);
        var rig = new PetMachineTestRig(machine);

        var screen = RunUntilScreen(rig, "READY");

        screen.Should().Contain("READY.");
    }

    [PetRomFact]
    public void Boot4032_ShouldReachBasicReady()
    {
        var machine = PetMachine.Create(PetModel.Pet4032, Roms4032!);
        var rig = new PetMachineTestRig(machine);

        var screen = RunUntilScreen(rig, "READY", 40_000_000);

        screen.Should().Contain("READY.");
    }

    [PetRomFact]
    public void Boot8032_ShouldRunBasicExpressionWithBusinessKeyboard()
    {
        var machine = PetMachine.Create(PetModel.Pet8032, Roms8032!);
        var rig = new PetMachineTestRig(machine);
        RunUntilScreen(rig, "READY");

        rig.Type("PRINT 6*7\r");
        var screen = RunUntilScreen(rig, " 42", 30_000_000);

        screen.Should().Contain(" 42");
    }

    [PetRomFact]
    public void Frame_ShouldContainLitPixels_AfterBoot()
    {
        var machine = PetMachine.Create(PetModel.Pet2001ThirtyTwo, Roms2001_32!);
        var rig = new PetMachineTestRig(machine);
        RunUntilScreen(rig, "READY");
        var bus = (PetBus)machine.Machine.Bus;
        var frame = new uint[PetBus.CanvasWidth * PetBus.CanvasHeight];

        var version = bus.CopyFrameTo(frame);

        version.Should().BeGreaterThan(0);
        frame.Count(pixel => pixel != frame[0]).Should().BeGreaterThan(100, "tekst BASIC-a musi być widoczny w klatce");
    }

    [Fact]
    public void FrameVersion_ShouldAdvance_WhenScreenMemoryChanges()
    {
        var roms = new PetRomSet(new byte[0x2000], new byte[0x800], new byte[0x1000], new byte[0x800]);
        var machine = PetMachine.Create(PetModel.Pet2001ThirtyTwo, roms!);
        var bus = (PetBus)machine.Machine.Bus;
        var frame = new uint[PetBus.CanvasWidth * PetBus.CanvasHeight];
        var before = bus.CopyFrameTo(frame);

        bus.Write(0x8000, 1); // litera A

        bus.FrameVersion.Should().BeGreaterThan(before);
    }

    [PetRomFact]
    public void Cursor_ShouldBlinkInScreenMemory_AndRenderAsInverseBlock()
    {
        var machine = PetMachine.Create(PetModel.Pet2001ThirtyTwo, Roms2001_32!);
        var rig = new PetMachineTestRig(machine);
        RunUntilScreen(rig, "READY");
        var bus = (PetBus)machine.Machine.Bus;
        var frame = new uint[PetBus.CanvasWidth * PetBus.CanvasHeight];

        var cursor = FindInverseCell(rig, bus);
        cursor.Should().NotBeNull("KERNAL mruga kursorem, odwracając znak pod nim (bit 7 kodu ekranowego)");

        bus.CopyFrameTo(frame);
        var background = frame[0];
        var foreground = frame.First(pixel => pixel != background);
        var (row, column) = cursor!.Value;
        for (var y = 0; y < 16; y++)
        {
            for (var x = 0; x < 16; x++) Assert.Equal(foreground, frame[(bus.TextTop + (row * bus.RowPixelHeight) + y) * PetBus.CanvasWidth + (column * 16) + x]);
        }

        // Miganie: znak pod kursorem wraca do normalnej postaci, a po kilku ramkach znów się odwraca.
        WaitForCursorState(rig, bus, cursor.Value, inverse: false).Should().BeTrue("kursor gaśnie po kilkunastu ramkach");
        WaitForCursorState(rig, bus, cursor.Value, inverse: true).Should().BeTrue("kursor zapala się z powrotem");
    }

    [PetRomFact]
    public void Catalog_ShouldLoadFromD64OverIeee488()
    {
        var diskPath = NewDisk(("HELLO", [0x01, 0x04, 0x00, 0x00]));
        var machine = PetMachine.Create(PetModel.Pet4032, Roms4032!);
        var rig = new PetMachineTestRig(machine);
        var drive = (PetIeeeDiskDrive)((WpfApp4.Emu.Devices.Fdc.FloppyDriveSet)machine.Devices["floppy"]).Drives[0];
        drive.Insert(diskPath, writable: false);
        RunUntilScreen(rig, "READY", 40_000_000);

        rig.Type("LOAD\"$\",8\r");
        RunUntilScreen(rig, "SEARCHING FOR", 20_000_000);
        rig.Type("LIST\r");
        var screen = RunUntilScreen(rig, "BLOCKS FREE", 40_000_000);

        screen.Should().Contain("BLOCKS FREE", "katalog z D64 przechodzi przez magistralę IEEE-488 do BASIC-a");
        drive.HasDisk.Should().BeTrue();
        drive.ImageName.Should().Be(Path.GetFileName(diskPath));
    }

    [Trait("Category", "Slow")]
    [PetRomFact]
    public void Program_ShouldSaveLoadAndRunFromD64()
    {
        var diskPath = NewDisk();
        try
        {
            var machine = PetMachine.Create(PetModel.Pet4032, Roms4032!);
            var rig = new PetMachineTestRig(machine);
            var drive = (PetIeeeDiskDrive)((WpfApp4.Emu.Devices.Fdc.FloppyDriveSet)machine.Devices["floppy"]).Drives[0];
            drive.Insert(diskPath, writable: true);
            RunUntilScreen(rig, "READY", 40_000_000);

            rig.Type("10 PRINT \"PET OK\"\rSAVE\"PETOK\",8\r");
            RunUntilScreen(rig, "SAVING", 20_000_000);
            RunUntilScreen(rig, "READY", 20_000_000);
            Assert.Contains("PETOK", Names(drive.Image!.DirectoryEntries()));

            // Plik to dokładnie program: adres ładowania $0401 i tokeny, bez nazwy na początku.
            var written = D64Image.Open(diskPath);
            Assert.Equal<byte>([0x01, 0x04], written.ReadFile(written.DirectoryEntries()[0]).Take(2));

            rig.Type("NEW\r");
            RunUntilScreen(rig, "READY", 10_000_000);
            rig.Type("LOAD\"*\",8\r");
            rig.Run(10_000_000);

            // CLR przed RUN: "PET OK" ma pochodzić z uruchomionego programu, a nie z wcześniej wpisanej linii.
            rig.Type("\u0093RUN\r");
            var screen = RunUntilScreen(rig, "PET OK", 20_000_000);

            screen.Should().Contain("PET OK", "program z D64 ładuje się przez IEEE-488 i uruchamia");

            // Zapis jest utrwalony w pliku .d64 (kolejne włożenie obrazu widzi plik).
            Assert.Contains("PETOK", Names(D64Image.Open(diskPath).DirectoryEntries()));
        }
        finally
        {
            File.Delete(diskPath);
        }
    }

    [Trait("Category", "Slow")]
    [PetRomFact]
    public void Tape_ShouldSaveRewindAndLoadAProgramWithThePetKernal()
    {
        var built = PetMachine.Create(PetModel.Pet4032, Roms4032!);
        var bus = (PetBus)built.Devices["bus"];

        TapeRealRomTestSupport.RoundTrip(built.Machine, built.Devices, bus.Read,
            (start, data) =>
            {
                for (var index = 0; index < data.Length; index++) bus.Write((uint)(start + index), data[index]);
            }, 0x0401, "PRESS PLAY & RECORD", "PRESS PLAY", endExclusive: 0x0412);
    }

    [Fact]
    public void CharacterSet_ShouldBeSelectedByModel()
    {
        PetRomFiles.Characters(PetModel.Pet2001Eight)[0].Should().Be("pet-characters-1.bin", "2001 używa zestawu 901447-08 (charset 1)");
        PetRomFiles.Characters(PetModel.Pet2001ThirtyTwo)[0].Should().Be("pet-characters-1.bin");
        PetRomFiles.Characters(PetModel.Pet4032)[0].Should().Be("pet-characters-2.bin", "4032 używa zestawu 901447-10 (charset 2)");
        PetRomFiles.Characters(PetModel.Pet8032)[0].Should().Be("pet-characters-2.bin");
        PetRomFiles.Characters(PetModel.Pet2001Eight).Should().Contain("pet-characters.bin", "wspólny plik zostaje jako zapas");
    }

    [Fact]
    public void Frame_ShouldUseCharacterRomOfTheMachine()
    {
        // Ten sam kod ekranowy, dwa różne ROM-y znaków: klatki muszą się różnić.
        var solid = new byte[PetRomFiles.CharacterRomSize];
        solid.AsSpan(1 * 8, 8).Fill(0xFF);
        var empty = new byte[PetRomFiles.CharacterRomSize];
        static BuiltMachine Build(byte[] characters)
        {
            var roms = new PetRomSet(new byte[0x2000], new byte[0x800], new byte[0x1000], characters);
            return PetMachine.Create(PetModel.Pet2001ThirtyTwo, roms!);
        }

        var withSolid = (PetBus)Build(solid).Machine.Bus;
        var withEmpty = (PetBus)Build(empty).Machine.Bus;
        withSolid.Write(0x8000, 0x01);
        withEmpty.Write(0x8000, 0x01);
        var frameSolid = new uint[PetBus.CanvasWidth * PetBus.CanvasHeight];
        var frameEmpty = new uint[PetBus.CanvasWidth * PetBus.CanvasHeight];

        withSolid.CopyFrameTo(frameSolid);
        withEmpty.CopyFrameTo(frameEmpty);

        frameSolid.Count(pixel => pixel != frameSolid[^1]).Should().Be(256, "znak 1 to pełny blok 8x8 z ROM-u znaków");
        frameEmpty.Count(pixel => pixel != frameEmpty[^1]).Should().Be(0, "drugi ROM ma pusty znak 1");
    }

    [Fact]
    public void CrtcStartAddress_ShouldScrollTheScreen()
    {
        var characters = new byte[PetRomFiles.CharacterRomSize];
        characters.AsSpan(1 * 8, 8).Fill(0xFF);
        var roms = new PetRomSet(new byte[0x3000], new byte[0x800], new byte[0x1000], characters);
        var machine = PetMachine.Create(PetModel.Pet4032, roms!);
        var bus = (PetBus)machine.Machine.Bus;
        bus.Write(0x8000, 0x01);   // wiersz 0, kolumna 0
        bus.Write(0x8028, 0x01);   // wiersz 1, kolumna 0 (40 kolumn)
        var frame = new uint[PetBus.CanvasWidth * PetBus.CanvasHeight];

        SetCrtc(bus, 12, 0x00);
        SetCrtc(bus, 13, 0x28);    // adres startowy = 40 → wiersz 1 na górze ekranu
        bus.CopyFrameTo(frame);

        CellLit(frame, bus, row: 0, column: 0).Should().BeTrue("po przewinięciu na górze jest wcześniej drugi wiersz");
        CellLit(frame, bus, row: 1, column: 0).Should().BeFalse();
    }

    [Fact]
    public void CrtcRows_ShouldLimitVisibleText()
    {
        var characters = new byte[PetRomFiles.CharacterRomSize];
        characters.AsSpan(1 * 8, 8).Fill(0xFF);
        var roms = new PetRomSet(new byte[0x3000], new byte[0x800], new byte[0x1000], characters);
        var bus = (PetBus)PetMachine.Create(PetModel.Pet4032, roms!).Machine.Bus;
        bus.Write(0x8000, 0x01);   // wiersz 0
        bus.Write(0x8320, 0x01);   // wiersz 20 (20 * 40 = 800)
        var frame = new uint[PetBus.CanvasWidth * PetBus.CanvasHeight];

        SetCrtc(bus, 6, 10);       // R6 = 10 widocznych wierszy
        bus.CopyFrameTo(frame);

        CellLit(frame, bus, row: 0, column: 0).Should().BeTrue();
        CellLit(frame, bus, row: 20, column: 0).Should().BeFalse("wiersz 20 leży poza obszarem R6");
    }

    [Fact]
    public void Banking_ShouldSwitchExpansionRam_WhenRegisterSelectsBank()
    {
        var bus = CreateBus8096();

        bus.Write(PetBus.ExpansionRegisterAddress, 0x80); // rozszerzenie włączone, bank 0 w oknie 8000h-BFFFh
        bus.Write(0x9000, 0x11);
        bus.Write(PetBus.ExpansionRegisterAddress, 0x84); // bit 2: bank 2
        bus.Read(0x9000).Should().NotBe(0x11, "bank 2 to inna pamięć niż bank 0");
        bus.Write(0x9000, 0x22);
        bus.Read(0x9000).Should().Be(0x22);
        bus.Write(PetBus.ExpansionRegisterAddress, 0x80);
        bus.Read(0x9000).Should().Be(0x11, "po powrocie do banku 0 widać jego zawartość");
    }

    [Fact]
    public void Banking_ShouldHideScreenAndIo_UntilPeekThroughBitsAreSet()
    {
        var bus = CreateBus8096();
        bus.Write(0x8000, 0x55);                          // znak w pamięci ekranu (rozszerzenie jeszcze wyłączone)
        bus.Write(PetBus.ExpansionRegisterAddress, 0x80); // rozszerzenie bez peek-through

        bus.Read(0x8000).Should().NotBe(0x55, "pod 8000h jest bank pamięci, nie ekran");
        bus.Write(PetBus.ExpansionRegisterAddress, 0xA0); // bit 5: przezroczyste okno ekranu
        bus.Read(0x8000).Should().Be(0x55);

        bus.Write(PetBus.ExpansionRegisterAddress, 0x80);
        bus.Write(0xE810, 0x5A);                          // trafia do banku, nie do PIA1
        bus.Read(0xE810).Should().Be(0x5A);
        bus.Write(PetBus.ExpansionRegisterAddress, 0xC0); // bit 6: przezroczyste okno I/O
        bus.Read(0xE810).Should().NotBe(0x5A, "pod E810h jest PIA1, nie pamięć banku");
    }

    [Fact]
    public void Banking_ShouldProtectSelectedBank_WhenWriteProtectBitIsSet()
    {
        var bus = CreateBus8096();
        bus.Write(PetBus.ExpansionRegisterAddress, 0x80);
        bus.Write(0x9000, 0x33);
        bus.Write(PetBus.ExpansionRegisterAddress, 0x81); // bit 0: blokada zapisu banków 0/2

        bus.Write(0x9000, 0x44);

        bus.Read(0x9000).Should().Be(0x33, "zapis do zablokowanego banku jest ignorowany");
        bus.Write(PetBus.ExpansionRegisterAddress, 0x80);
        bus.Write(0x9000, 0x55);
        bus.Read(0x9000).Should().Be(0x55);
    }

    [Fact]
    public void Banking_ShouldWriteRegisterValueThroughToSelectedBank()
    {
        var bus = CreateBus8096();
        bus.Write(PetBus.ExpansionRegisterAddress, 0x80); // w oknie C000h-FFFFh bank 1

        bus.Write(PetBus.ExpansionRegisterAddress, 0x88); // zapis przechodzi do banku 1, potem wybiera bank 3 (bit 3)
        bus.Write(PetBus.ExpansionRegisterAddress, 0x80); // powrót do banku 1

        bus.Read(PetBus.ExpansionRegisterAddress).Should().Be(0x88, "zapis do FFF0h trafia też do pamięci wybranego banku");
    }

    [PetRomFact]
    public void Boot8096_ShouldReachReadyInNormalConfiguration()
    {
        var roms = Load("pet-8096");
        Assert.NotNull(roms);
        var machine = PetMachine.Create(PetModel.Pet8096, roms!);
        var rig = new PetMachineTestRig(machine);

        var screen = RunUntilScreen(rig, "READY", 40_000_000);

        screen.Should().Contain("READY");
        var bus = (PetBus)machine.Machine.Bus;
        bus.HasExpansionMemory.Should().BeTrue();
        bus.ExpansionRegister.Should().Be(0x00, "KERNAL 8096 startuje w konfiguracji jak 8032 (bez banków)");
        bus.Columns.Should().Be(80, "8096 ma 80 kolumn");
    }

    private static PetBus CreateBus8096()
    {
        var roms = new PetRomSet(new byte[0x3000], new byte[0x800], new byte[0x1000], new byte[PetRomFiles.CharacterRomSize]);
        return (PetBus)PetMachine.Create(PetModel.Pet8096, roms!).Machine.Bus;
    }

    [PetRomFact]
    public void Boot8032_ShouldProgramCrtcAndRender80Columns()
    {
        var roms = Load("pet-8032");
        Assert.NotNull(roms);
        var machine = PetMachine.Create(PetModel.Pet8032, roms!);
        var rig = new PetMachineTestRig(machine);
        RunUntilScreen(rig, "READY", 40_000_000);
        var bus = (PetBus)machine.Machine.Bus;

        bus.Crtc.Should().NotBeNull();
        bus.Crtc!.DisplayedRows.Should().Be(25, "KERNAL programuje 25 wierszy tekstu");
        bus.Crtc.RasterLinesPerRow.Should().Be(9, "KERNAL ustawia 9 linii rastra na wiersz znaków (R9)");
        bus.Columns.Should().Be(80, "8032 ma 80 kolumn");
    }

    [Fact]
    public void Frame_ShouldBe640Wide_For80ColumnModels()
    {
        var characters = new byte[0x800];
        characters.AsSpan(1 * 8, 8).Fill(0xFF); // znak 1 = pełny blok, żeby było co rysować na syntetycznym ROM-ie
        var roms = new PetRomSet(new byte[0x3000], new byte[0x800], new byte[0x1000], characters);
        var machine = PetMachine.Create(PetModel.Pet8032, roms!);
        var bus = (PetBus)machine.Machine.Bus;
        var frame = new uint[PetBus.CanvasWidth * PetBus.CanvasHeight];

        Assert.Equal((640, 450), bus.FrameSize);
        bus.Write((uint)(0x8000 + (bus.Columns * bus.Rows) - 1), 0x01); // litera A w ostatniej komórce ekranu 80-kolumnowego
        bus.CopyFrameTo(frame);

        var lastCellLit = false;
        for (var y = bus.TextTop + (24 * bus.RowPixelHeight); y < bus.TextTop + (25 * bus.RowPixelHeight); y++)
        {
            for (var x = 632; x < 640; x++) lastCellLit |= frame[(y * 640) + x] != frame[0];
        }
        lastCellLit.Should().BeTrue("ostatnia kolumna 80-znakowego ekranu musi być w klatce");
    }

    /// <summary>Ustawia rejestr CRTC (R12/R13 = adres startowy, R6 = wiersze, R1 = kolumny).</summary>
    private static void SetCrtc(PetBus bus, uint register, byte value)
    {
        bus.Write(PetBus.CrtcAddress, (byte)register);
        bus.Write(PetBus.CrtcAddress + 1, value);
    }

    /// <summary>Czy komórka znaku (8x8) ma zapalony piksel (tło bierzemy z ostatniego piksela klatki).</summary>
    private static bool CellLit(uint[] frame, PetBus bus, int row, int column)
    {
        var background = frame[^1];
        var width = PetBus.CanvasWidth / bus.Columns;
        for (var y = 0; y < 16; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (frame[(bus.TextTop + (row * bus.RowPixelHeight) + y) * PetBus.CanvasWidth + (column * width) + x] != background) return true;
            }
        }

        return false;
    }

    private static (int Row, int Column)? FindInverseCell(PetMachineTestRig rig, PetBus bus)
    {
        for (var chunk = 0; chunk < 60; chunk++)
        {
            var cells = bus.TextCells;
            var index = cells[..(bus.Columns * bus.Rows)].IndexOfAnyInRange((byte)0x80, (byte)0xFF);
            if (index >= 0) return (index / bus.Columns, index % bus.Columns);
            rig.Run(20_000);
        }
        return null;
    }

    private static bool WaitForCursorState(PetMachineTestRig rig, PetBus bus, (int Row, int Column) cell, bool inverse)
    {
        for (var chunk = 0; chunk < 80; chunk++)
        {
            var cells = bus.TextCells;
            var value = cells[(cell.Row * bus.Columns) + cell.Column];
            if ((value >= 0x80) == inverse) return true;
            rig.Run(20_000);
        }
        return false;
    }
}

/// <summary>Uruchamia maszynę PET w teście i czyta tekst z pamięci ekranu (kody ekranowe: A = 1).</summary>
internal sealed class PetMachineTestRig(BuiltMachine machine)
{
    private readonly PetBus _bus = (PetBus)machine.Machine.Bus;

    public void Run(long cycles) => machine.Machine.Run(cycles, CancellationToken.None);

    public void Type(string text)
    {
        foreach (var character in text) ((PetKeyboard)machine.Devices["keyboard"]).TryEnqueueInput((byte)character);
    }

    public string ScreenText()
    {
        var cells = new byte[_bus.Columns * _bus.Rows];
        _bus.TextCells.CopyTo(cells);
        var builder = new StringBuilder();
        for (var row = 0; row < _bus.Rows; row++)
        {
            var line = new StringBuilder();
            for (var column = 0; column < _bus.Columns; column++) line.Append(ToChar(cells[row * _bus.Columns + column]));
            var text = line.ToString().TrimEnd();
            if (text.Length > 0) builder.AppendLine(text);
        }
        return builder.ToString();
    }

    private static char ToChar(byte screenCode) => screenCode switch
    {
        0 => '@',
        >= 1 and <= 26 => (char)('A' + screenCode - 1),
        27 => '[',
        29 => ']',
        >= 32 and <= 63 => (char)screenCode,
        _ => ' ',
    };
}

/// <summary>Test na prawdziwych ROM-ach z roms/pet; pomijany, gdy ich nie ma.</summary>
public sealed class PetRomFactAttribute : FactAttribute
{
    public PetRomFactAttribute()
    {
        if (PetMachineTests.RomDirectory() is null) Skip = "Brak ROM-ów PET w roms/pet.";
    }
}

public sealed class PetRomTheoryAttribute : TheoryAttribute
{
    public PetRomTheoryAttribute()
    {
        if (PetMachineTests.RomDirectory() is null) Skip = "Brak ROM-ów PET w roms/pet.";
    }
}
