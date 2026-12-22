using System.Text;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pet.Tests;

/// <summary>
/// Zachowania, które widać dopiero na prawdziwych ROM-ach: tempo przerwania, klawisze z Shiftem, dźwięk CB2 i migawka.
/// </summary>
public sealed class PetRealRomFidelityTests
{
    private static (BuiltMachine Built, PetBus Bus, PetMachineTestRig Rig) Boot(PetModel model)
    {
        var roms = PetMachineTests.Load(model)!;
        var built = PetMachine.Create(model, roms);
        var rig = new PetMachineTestRig(built);
        rig.Run(4_000_000);
        Assert.Contains("READY.", rig.ScreenText());
        return (built, (PetBus)built.Machine.Bus, rig);
    }

    private static void Type(PetMachineTestRig rig, string text, long settle = 2_000_000)
    {
        rig.Type(text);
        rig.Run((text.Length * 140_000L) + settle);
    }

    /// <summary>BASIC 1/2 i 4 zapisują program bajt w bajt, a komendy kanału 15 działają przez OPEN i PRINT#.</summary>
    [PetRomTheory]
    [InlineData("pet-2001-32k")]
    [InlineData("pet-4000-32k")]
    [InlineData("pet-8000-96k")]
    public void Kernal_SavesTheExactProgram_AndSendsDosCommands(string key)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pet-kernal-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var (built, bus, rig) = Boot(PetModel.For(key)!);
            var drive = (PetIeeeDiskDrive)((FloppyDriveSet)built.Devices["floppy"]).Drives[0];
            drive.Insert(path, writable: true);

            Type(rig, "10 REM X\r");
            var program = Enumerable.Range(0x0401, 10).Select(address => bus.Peek((ushort)address)).ToArray();
            Type(rig, "SAVE\"0:ONE\",8\r", 6_000_000);

            var image = D64Image.Open(path);
            var file = image.ReadFile(Assert.Single(image.DirectoryEntries()));
            Assert.Equal<byte>([0x01, 0x04, .. program], file);

            Type(rig, "OPEN15,8,15\r");
            Type(rig, "PRINT#15,\"R0:TWO=ONE\"\r", 6_000_000);
            Assert.Equal("TWO", Encoding.ASCII.GetString(Assert.Single(D64Image.Open(path).DirectoryEntries()).Name));
            Type(rig, "PRINT#15,\"S0:TWO\"\r", 6_000_000);
            Assert.Empty(D64Image.Open(path).DirectoryEntries());
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>OPEN/PRINT#/CLOSE zapisuje plik SEQ, a INPUT# czyta go z powrotem.</summary>
    [PetRomTheory]
    [InlineData("pet-2001-32k")]
    [InlineData("pet-4000-32k")]
    [InlineData("pet-8000-32k")]
    public void Basic_WritesAndReadsASequentialFile(string key)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pet-seq-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var (built, _, rig) = Boot(PetModel.For(key)!);
            ((FloppyDriveSet)built.Devices["floppy"]).Drives[0].Insert(path, writable: true);

            Type(rig, "OPEN2,8,2,\"0:NOTES,S,W\":PRINT#2,\"ABC\":CLOSE2\r", 6_000_000);
            var image = D64Image.Open(path);
            var file = Assert.Single(image.DirectoryEntries());
            Assert.Equal(D64Image.FileType.Seq, file.Type);
            // BASIC 2 dopisuje po PRINT# także LF, BASIC 4 tylko CR.
            Assert.Equal<byte>("ABC\r"u8.ToArray(), image.ReadFile(file).Take(4));

            Type(rig, "10 OPEN2,8,2,\"NOTES,S,R\":INPUT#2,A$:CLOSE2:PRINT\"GOT \";A$\r", 1_000_000);
            Type(rig, "RUN\r", 6_000_000);
            Assert.Contains("GOT ABC", rig.ScreenText());
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Odświeżanie obrazu daje jedno przerwanie na ramkę (CB1 PIA1), a KERNAL liczy w nim zegar TI, który ma iść
    /// 60 jiffy na sekundę: w 2001 przy 60 Hz po jednym na ramkę, w EDIT ROM-ach 50 Hz z dodatkowym co piątą.
    /// </summary>
    [PetRomTheory]
    [InlineData("pet-2001-32k")]
    [InlineData("pet-4000-32k")]
    [InlineData("pet-8000-32k")]
    public void JiffyClock_RunsAtSixtyPerSecond(string key)
    {
        var (_, bus, rig) = Boot(PetModel.For(key)!);
        int Jiffies() => (bus.Peek(0x8D) << 16) | (bus.Peek(0x8E) << 8) | bus.Peek(0x8F);
        var before = Jiffies();

        rig.Run(5 * PetModel.PalClockHz);

        Assert.InRange(Jiffies() - before, 296, 304);
    }

    /// <summary>CLR to Shift+HOME: ma działać za każdym razem, niezależnie od chwili skanowania klawiatury.</summary>
    [PetRomTheory]
    [InlineData("pet-4000-32k")]
    [InlineData("pet-8000-32k")]
    public void Clear_WorksWhereverTheKeyboardScanIs(string key)
    {
        var (_, _, rig) = Boot(PetModel.For(key)!);
        for (var offset = 0; offset < 20; offset++)
        {
            Type(rig, "XYZ", 100_000 + (offset * 1_009));
            rig.Type("\u0093");
            rig.Run(400_000);
            Assert.DoesNotContain("XYZ", rig.ScreenText());
        }
    }

    [PetRomFact]
    public void GraphicsKeyboard_TypesShiftedCursorKeysAndClear()
    {
        var (_, bus, rig) = Boot(PetModel.Pet4032);

        rig.Type("\u0093"); // CLR = Shift+HOME
        rig.Run(500_000);
        Assert.DoesNotContain("READY.", rig.ScreenText());

        // W dół, w prawo, "A", w górę, w lewo, "B": B ląduje wiersz wyżej, w miejscu A.
        Type(rig, "\u0011\u001DA\u0091\u009DB", 500_000);

        Assert.Equal(2, bus.TextCells[1]);          // wiersz 0, kolumna 1
        Assert.Equal(1, bus.TextCells[40 + 1]);     // wiersz 1, kolumna 1
    }

    /// <summary>PA4 PIA1 to styk klawiszy magnetofonu: przy zatrzymanej taśmie KERNAL prosi o PLAY i czeka.</summary>
    [PetRomFact]
    public void Load_AsksForPlay_UntilAKeyOnTheRecorderIsDown()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pet-sense-{Guid.NewGuid():N}.tap");
        var (built, _, rig) = Boot(PetModel.Pet4032);
        var deck = (CassetteDeck)built.Devices["cassette"];
        try
        {
            deck.Insert(path, writable: true);
            Type(rig, "LOAD\r");
            Assert.Contains("PRESS PLAY ON TAPE #1", rig.ScreenText());
            Assert.DoesNotContain("SEARCHING", rig.ScreenText());
            Assert.False(deck.MotorOn);

            // Czujnik nie rozróżnia klawiszy, a na pustej taśmie PLAY od razu by odskoczył, więc wciskamy nagrywanie.
            deck.Record();
            rig.Run(1_000_000);

            Assert.Contains("SEARCHING", rig.ScreenText());
            Assert.True(deck.MotorOn);
        }
        finally
        {
            deck.Eject();
            File.Delete(path);
        }
    }

    /// <summary>
    /// CA2 układu VIA wybiera połowę generatora znaków (POKE 59468,14 i 12). 8032 startuje w trybie tekstowym,
    /// więc napis powitalny jest małymi literami.
    /// </summary>
    [PetRomFact]
    public void CharacterSet_FollowsViaCa2()
    {
        var (_, bus, rig) = Boot(PetModel.Pet8032);
        var rom = PetMachineTests.Load("pet-8032")!.Characters.ToArray();
        var ready = rig.ScreenText().Split('\n').Select(line => line.TrimEnd()).ToList();
        var cell = bus.TextCells.ToArray().AsSpan().IndexOf(new byte[] { 18, 5, 1, 4, 25 }); // "READY"
        Assert.True(cell >= 0, string.Join('|', ready));

        Assert.Equal(Glyph(rom, 0x400, 18), CellBits(bus, cell));

        Type(rig, "POKE59468,12\r");
        cell = bus.TextCells.ToArray().AsSpan().IndexOf(new byte[] { 18, 5, 1, 4, 25 });
        Assert.Equal(Glyph(rom, 0, 18), CellBits(bus, cell));
    }

    /// <summary>KERNAL 8032 ustawia 9 linii na wiersz (R9=8), 4032 osiem: dziewiąta linia jest pusta.</summary>
    [PetRomTheory]
    [InlineData("pet-4000-32k", 8)]
    [InlineData("pet-8000-32k", 9)]
    public void RowHeight_FollowsTheCrtc(string key, int lines)
    {
        var (_, bus, _) = Boot(PetModel.For(key)!);

        Assert.Equal(lines * 2, bus.RowPixelHeight);
        Assert.Equal((PetBus.CanvasHeight - (25 * lines * 2)) / 2, bus.TextTop);
    }

    private static string Glyph(byte[] rom, int set, int code) => Convert.ToHexString(rom, set + (code * 8), 8);

    /// <summary>Osiem linii znaku z komórki klatki, po jednym piksele na bit.</summary>
    private static string CellBits(PetBus bus, int cell)
    {
        var frame = new uint[PetBus.CanvasWidth * PetBus.CanvasHeight];
        bus.CopyFrameTo(frame);
        var scale = PetBus.CanvasWidth / (bus.Columns * 8);
        var left = (cell % bus.Columns) * 8 * scale;
        var top = bus.TextTop + ((cell / bus.Columns) * bus.RowPixelHeight);
        var bits = new byte[8];
        for (var line = 0; line < 8; line++)
            for (var bit = 0; bit < 8; bit++)
                if (frame[((top + (line * 2)) * PetBus.CanvasWidth) + left + (bit * scale)] != frame[0]) bits[line] |= (byte)(0x80 >> bit);
        return Convert.ToHexString(bits);
    }

    [PetRomFact]
    public void BusinessKeyboard_TypesShiftedPunctuation()
    {
        var (_, _, rig) = Boot(PetModel.Pet8032);

        Type(rig, "PRINT\"!#$%&'()*+<>?=\"\r");

        Assert.Contains("\n!#$%&'()*+<>?=", rig.ScreenText().Replace("\r", string.Empty));
    }

    /// <summary>
    /// Klasyczny dźwięk PET-a: rejestr przesuwny VIA w trybie swobodnym (ACR=16) taktowany T2=100 z wzorcem 15.
    /// Okres to 8 przesunięć po 2*(100+2) cykli, czyli około 613 Hz.
    /// </summary>
    [PetRomFact]
    public void Cb2Sound_HasTheFrequencySetByTheClassicPokes()
    {
        var (_, bus, rig) = Boot(PetModel.Pet4032);
        Type(rig, "POKE59467,16:POKE59466,15:POKE59464,100\r");
        var drain = new short[bus.SampleRate];
        _ = bus.ReadSamples(drain);

        rig.Run(PetModel.PalClockHz / 2);
        var samples = new short[bus.SampleRate / 2];
        var count = bus.ReadSamples(samples);

        var rising = 0;
        for (var i = 1; i < count; i++)
            if (samples[i - 1] < 0 && samples[i] > 0) rising++;
        Assert.InRange(rising * (double)bus.SampleRate / count, 595, 630);
    }

    [PetRomFact]
    public void Snapshot_RestoresScreenAndKeepsTheMachineRunning()
    {
        var (built, _, rig) = Boot(PetModel.Pet8032);
        Type(rig, "X=41\r");
        var snapshot = (IMachineSnapshot)built.Machine.Cpu;
        var sections = snapshot.CaptureSections();
        var screen = rig.ScreenText();

        var other = PetMachine.Create(PetModel.Pet8032, PetMachineTests.Load("pet-8032")!);
        ((IMachineSnapshot)other.Machine.Cpu).RestoreSections(sections);
        var restored = new PetMachineTestRig(other);

        Assert.Equal(screen, restored.ScreenText());
        Type(restored, "PRINTX+1\r");
        Assert.Contains("42", restored.ScreenText());
    }

    [Fact]
    public void Snapshot_WithAMissingSection_IsRefused()
    {
        var roms = new PetRomSet(new byte[0x3000], new byte[0x800], new byte[0x1000], new byte[0x800]);
        var snapshot = (IMachineSnapshot)PetMachine.Create(PetModel.Pet4032, roms).Machine.Cpu;
        var sections = new Dictionary<string, byte[]>(snapshot.CaptureSections());
        sections.Remove("bus");

        Assert.Throws<ArgumentException>(() => snapshot.RestoreSections(sections));
    }
}
