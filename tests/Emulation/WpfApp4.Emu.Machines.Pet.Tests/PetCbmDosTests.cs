using System.Text;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;

namespace WpfApp4.Emu.Machines.Pet.Tests;

/// <summary>CBM DOS na obrazie D64 i napęd IEEE-488 bez ROM-ów: pliki, katalog, komendy kanału 15 i ochrona pliku hosta.</summary>
public sealed class PetCbmDosTests
{
    private static CbmDosEngine EngineWithDisk(bool writable = true)
    {
        var engine = new CbmDosEngine { Writable = writable };
        engine.AttachImage(new D64DosImage(D64Image.CreateBlank(35, "TEST")));
        return engine;
    }

    private static D64Image Disk(CbmDosEngine engine) => ((D64DosImage)engine.Image!).Image;

    private static string[] Names(CbmDosEngine engine) =>
        [.. Disk(engine).DirectoryEntries().Select(entry => Encoding.ASCII.GetString(entry.Name))];

    // The same call order as PetIeeeBus: OPEN with a name, data on a channel, CLOSE.
    private static void Open(CbmDosEngine engine, byte channel, string name)
    {
        engine.OpenName(channel);
        foreach (var character in name) engine.ReceiveByte((byte)character);
        engine.EndTransfer();
    }

    private static void Send(CbmDosEngine engine, byte channel, IEnumerable<byte> bytes)
    {
        engine.SelectChannel(channel);
        foreach (var value in bytes) engine.ReceiveByte(value);
        engine.EndTransfer();
    }

    /// <summary>SAVE tak jak KERNAL PET-a: OPEN na kanale 1 z nazwą, dane, CLOSE.</summary>
    private static void SaveProgram(CbmDosEngine engine, string name, byte[] data)
    {
        Open(engine, 1, name);
        Send(engine, 1, data);
        engine.CloseFile(1);
    }

    private static byte[] ReadChannel(CbmDosEngine engine)
    {
        var bytes = new List<byte>();
        while (engine.TryGetByte(out var value)) bytes.Add(value);
        return [.. bytes];
    }

    private static string Status(CbmDosEngine engine)
    {
        engine.SelectChannel(15);
        return Encoding.ASCII.GetString(ReadChannel(engine));
    }

    private static string Command(CbmDosEngine engine, string text)
    {
        Send(engine, 15, Encoding.ASCII.GetBytes(text));
        return Status(engine);
    }

    private static byte[]? Load(CbmDosEngine engine, string name)
    {
        Open(engine, 0, name);
        engine.SelectChannel(0);
        var data = ReadChannel(engine);
        engine.CloseFile(0);
        return data.Length == 0 ? null : data;
    }

    private static byte[] FileBytes(CbmDosEngine engine, string name) =>
        Disk(engine).ReadFile(Assert.Single(Disk(engine).DirectoryEntries(), entry => Encoding.ASCII.GetString(entry.Name) == name));

    [Fact]
    public void TwoOpenFiles_KeepTheirOwnPositions()
    {
        var engine = EngineWithDisk();
        Disk(engine).WriteFile("A", [1, 2, 3], D64Image.FileType.Seq);
        Disk(engine).WriteFile("B", [7, 8], D64Image.FileType.Seq);
        Open(engine, 2, "0:A,SEQ,R");
        Open(engine, 3, "0:B,SEQ,R");
        var read = new List<(byte Value, bool Eoi)>();

        foreach (byte channel in new byte[] { 2, 3, 2, 3, 2 })
        {
            engine.SelectChannel(channel);
            Assert.True(engine.TryGetByte(out var value));
            read.Add((value, engine.EoiPending));
        }

        Assert.Equal([(1, false), (7, false), (2, false), (8, true), (3, true)], read.Select(r => ((int)r.Value, r.Eoi)));
    }

    [Fact]
    public void Untalk_DoesNotRewindTheFile()
    {
        var engine = EngineWithDisk();
        Disk(engine).WriteFile("A", [1, 2, 3, 4, 5], D64Image.FileType.Seq);
        Open(engine, 2, "A");
        engine.SelectChannel(2);
        for (var i = 0; i < 3; i++) Assert.True(engine.TryGetByte(out _));

        engine.EndTransfer();
        engine.SelectChannel(2);

        Assert.True(engine.TryGetByte(out var next));
        Assert.Equal(4, next);
    }

    [Fact]
    public void SequentialWrite_AppearsOnlyAfterClose()
    {
        var engine = EngineWithDisk();
        Open(engine, 2, "@0:x,SEQ,W");
        Assert.StartsWith("00, OK", Status(engine));

        Send(engine, 2, [1, 2]);
        Send(engine, 2, [3]);
        Assert.Empty(Names(engine));
        engine.CloseFile(2);

        var entry = Assert.Single(Disk(engine).DirectoryEntries());
        Assert.Equal(D64Image.FileType.Seq, entry.Type);
        Assert.Equal(new byte[] { 1, 2, 3 }, FileBytes(engine, "X"));
    }

    [Fact]
    public void Append_AddsToTheEnd()
    {
        var engine = EngineWithDisk();
        Disk(engine).WriteFile("LOG", [1, 2], D64Image.FileType.Seq);

        Open(engine, 2, "0:LOG,SEQ,A");
        Send(engine, 2, [3]);
        engine.CloseFile(2);

        Assert.Equal(new byte[] { 1, 2, 3 }, FileBytes(engine, "LOG"));
    }

    [Theory]
    [InlineData("MISSING,SEQ,R", "62")]
    [InlineData("MISSING,SEQ,A", "62")]
    [InlineData("OLD,SEQ,W", "63")]
    [InlineData("NEW,REL,W", "64")]
    [InlineData("BAD*NAME,SEQ,W", "33")]
    public void OpenErrors_AreReportedAtOpen(string name, string code)
    {
        var engine = EngineWithDisk();
        Disk(engine).WriteFile("OLD", [1], D64Image.FileType.Seq);

        Open(engine, 2, name);

        Assert.StartsWith(code + ",", Status(engine));
        Send(engine, 2, [9]);
        engine.CloseFile(2);
        Assert.Equal(["OLD"], Names(engine));
    }

    [Fact]
    public void ProtectedDisk_RefusesAFileForWritingAtOpen()
    {
        var engine = EngineWithDisk(writable: false);

        Open(engine, 2, "NEW,SEQ,W");

        Assert.StartsWith("26,", Status(engine));
    }

    [Fact]
    public void ResetWithAnOpenWrite_LeavesTheImageAsItWas()
    {
        var engine = EngineWithDisk();
        Disk(engine).WriteFile("KEEP", [1], D64Image.FileType.Seq);
        var before = Disk(engine).ToBytes();
        Open(engine, 2, "@0:KEEP,SEQ,W");
        Send(engine, 2, [9, 9, 9]);

        engine.ResetChannels();
        engine.CloseFile(2);

        Assert.Equal(before, Disk(engine).ToBytes());
    }

    [Fact]
    public void FullDisk_ReportsAnError_AndKeepsTheFileBeingReplaced()
    {
        var engine = EngineWithDisk();
        Disk(engine).WriteFile("KEEP", [1, 2, 3], D64Image.FileType.Seq);
        Open(engine, 2, "@0:KEEP,SEQ,W");

        Send(engine, 2, new byte[200_000]);
        engine.CloseFile(2);

        Assert.StartsWith("72,DISK FULL", Status(engine));
        Assert.Equal(new byte[] { 1, 2, 3 }, FileBytes(engine, "KEEP"));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(254)]
    [InlineData(600)]
    public void SavedProgram_LoadsBackByteForByte(int length)
    {
        var engine = EngineWithDisk();
        var data = Enumerable.Range(0, length).Select(value => (byte)value).ToArray();

        SaveProgram(engine, "0:PROG", data);

        Assert.Equal(data, Load(engine, "PROG"));
        Assert.Equal(data, Load(engine, "PR*"));
    }

    [Fact]
    public void NineFiles_ExtendTheDirectory_WithoutUsingTheDirectoryTrackForData()
    {
        var engine = EngineWithDisk();
        for (var i = 0; i < 20; i++) SaveProgram(engine, $"FILE{i}", [0x01, 0x04, (byte)i]);

        Assert.Equal(20, Names(engine).Length);
        Assert.All(Disk(engine).DirectoryEntries(), entry => Assert.NotEqual(D64Image.DirectoryTrack, entry.Track));
        Assert.Equal(new byte[] { 0x01, 0x04, 19 }, Load(engine, "FILE19"));
    }

    [Fact]
    public void SavingOverAFile_IsRefusedUnlessReplaceIsAsked()
    {
        var engine = EngineWithDisk();
        SaveProgram(engine, "A", [0x01, 0x04, 1]);

        SaveProgram(engine, "A", [0x01, 0x04, 2]);
        Assert.StartsWith("63,FILE EXISTS", Status(engine));
        Assert.Equal(new byte[] { 0x01, 0x04, 1 }, Load(engine, "A"));

        SaveProgram(engine, "@0:A", [0x01, 0x04, 2]);
        Assert.Equal(new byte[] { 0x01, 0x04, 2 }, Load(engine, "A"));
        Assert.Single(Names(engine));
    }

    [Fact]
    public void ScratchRenameAndValidate_ChangeTheDirectory()
    {
        var engine = EngineWithDisk();
        var free = Disk(engine).FreeBlocks();
        SaveProgram(engine, "OLD", Enumerable.Repeat((byte)0x41, 600).ToArray());
        SaveProgram(engine, "OTHER", [0x01, 0x04, 0]);

        Assert.StartsWith("00, OK", Command(engine, "R0:NEW=OLD"));
        Assert.StartsWith("63,FILE EXISTS", Command(engine, "R:OTHER=NEW"));
        Assert.StartsWith("62,FILE NOT FOUND", Command(engine, "R:X=MISSING"));
        Assert.StartsWith("00, OK", Command(engine, "V"));
        Assert.Equal(["NEW", "OTHER"], Names(engine));
        Assert.Equal(free - 4, Disk(engine).FreeBlocks());
        Assert.StartsWith("00, OK", Command(engine, "S0:NEW"));
        Assert.StartsWith("62,FILE NOT FOUND", Command(engine, "S0:NEW"));
        Assert.Equal(free - 1, Disk(engine).FreeBlocks());
    }

    [Fact]
    public void MissingFile_DoesNotReturnThePreviousOne()
    {
        var engine = EngineWithDisk();
        SaveProgram(engine, "A", [0x01, 0x04, 1]);
        Open(engine, 2, "A,PRG,R");

        Assert.Null(Load(engine, "NOPE"));
        Assert.StartsWith("62,FILE NOT FOUND", Status(engine));
    }

    [Theory]
    [InlineData("$")]
    [InlineData("$0")]
    public void Dollar_ReturnsTheDirectoryListing(string name)
    {
        var engine = EngineWithDisk();
        SaveProgram(engine, "PETOK", [0x01, 0x04, 0]);

        var listing = Encoding.ASCII.GetString(Load(engine, name)!);

        Assert.Contains("TEST", listing);
        Assert.Contains("PETOK", listing);
        Assert.Contains("BLOCKS FREE", listing);
    }

    [Fact]
    public void WriteProtectedDisk_RefusesSaveAndScratch()
    {
        var engine = EngineWithDisk(writable: false);

        SaveProgram(engine, "PETOK", [0x01, 0x04, 0]);

        Assert.Empty(Names(engine));
        Assert.StartsWith("00, OK", Command(engine, "I"));
        Assert.StartsWith("26,WRITE PROTECT ON", Command(engine, "S0:PETOK"));
        Assert.StartsWith("26,WRITE PROTECT ON", Command(engine, "V"));
    }

    [Fact]
    public void StatusChannel_EndsAtCarriageReturnWithEoi_AndCanBeReadAgain()
    {
        var engine = EngineWithDisk();

        Assert.Equal("73,CBM DOS V2.6 4040,00,00\r", Status(engine));
        Assert.True(engine.EoiPending);
        Assert.False(engine.DataAvailable);
        Assert.StartsWith("73,CBM DOS V2.6", Status(engine));
    }

    [Fact]
    public void DamagedChain_GivesADosError_InsteadOfAnException()
    {
        var image = D64Image.CreateBlank();
        var entry = image.WriteFile("BAD", [0x01, 0x04, 0]);
        var bytes = image.ToBytes();
        var offset = 0;
        for (var track = 1; track < entry.Track; track++) offset += D64Image.SectorsIn(track) * 256;
        bytes[offset + (entry.Sector * 256)] = 99; // next track outside the disk
        var engine = new CbmDosEngine();
        engine.AttachImage(new D64DosImage(new D64Image(bytes)));

        Open(engine, 0, "BAD");

        Assert.StartsWith("66,ILLEGAL TRACK OR SECTOR", Status(engine));
    }

    [Fact]
    public void Drive_WritesChangesToTheD64File_ButNeverOverAPrgFile()
    {
        var disk = Path.Combine(Path.GetTempPath(), $"pet-drive-{Guid.NewGuid():N}.d64");
        var program = Path.ChangeExtension(disk, ".prg");
        try
        {
            D64Image.CreateBlank().Save(disk);
            File.WriteAllBytes(program, [0x01, 0x04, 7]);
            var drive = new PetIeeeDiskDrive(8);

            drive.Insert(disk, writable: true);
            SaveProgram(drive.Engine, "KEEP", [0x01, 0x04, 1]);
            Assert.Single(D64Image.Open(disk).DirectoryEntries());

            drive.Insert(program, writable: true);
            Assert.False(drive.IsWritable);
            SaveProgram(drive.Engine, "MORE", [0x01, 0x04, 2]);
            drive.Eject();
            Assert.Equal(new byte[] { 0x01, 0x04, 7 }, File.ReadAllBytes(program));
        }
        finally
        {
            File.Delete(disk);
            File.Delete(program);
        }
    }

    [Fact]
    public void Drive_KeepsTheDisk_WhenAnotherFileIsNotAnImage()
    {
        var disk = Path.Combine(Path.GetTempPath(), $"pet-drive-{Guid.NewGuid():N}.d64");
        var broken = Path.ChangeExtension(disk, ".d80");
        try
        {
            D64Image.CreateBlank().Save(disk);
            File.WriteAllBytes(broken, new byte[100]);
            var drive = new PetIeeeDiskDrive(8);
            drive.Insert(disk, writable: false);

            Assert.Throws<InvalidDataException>(() => drive.Insert(broken, writable: false));

            Assert.Equal(Path.GetFileName(disk), drive.ImageName);
            Assert.True(drive.HasDisk);
        }
        finally
        {
            File.Delete(disk);
            File.Delete(broken);
        }
    }

    [Theory]
    [InlineData("GAME!")]
    [InlineData("PART#2")]
    [InlineData("A+B")]
    [InlineData("\u00D4EST")] // a shifted PETSCII letter
    [InlineData("UNDER_SCORE")]
    public void Save_KeepsEveryByteOfANameTheDriveAccepts(string name)
    {
        var engine = EngineWithDisk();

        SaveProgram(engine, name, [0x01, 0x04, 5]);

        Assert.StartsWith("00, OK", Status(engine));
        Assert.Equal(Encoding.Latin1.GetBytes(name), Assert.Single(Disk(engine).DirectoryEntries()).Name);
        Assert.Equal(new byte[] { 0x01, 0x04, 5 }, Load(engine, name));
    }

    [Fact]
    public void Save_CutsALongNameToSixteenCharacters_AndLoadsItByTheFullName()
    {
        var engine = EngineWithDisk();

        SaveProgram(engine, "A VERY LONG PROGRAM", [0x01, 0x04, 6]);

        Assert.Equal(["A VERY LONG PROG"], Names(engine));
        Assert.Equal(new byte[] { 0x01, 0x04, 6 }, Load(engine, "A VERY LONG PROGRAM"));
    }
}
