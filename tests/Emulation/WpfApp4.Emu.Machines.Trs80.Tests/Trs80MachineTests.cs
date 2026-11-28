using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Trs80.Tests;

public sealed class Trs80MachineTests
{
    private const string Banner = "TRS-80 DEMO - NO LEVEL II ROM";

    [Fact]
    public void DemoRom_ShouldShowBannerAndEchoTypedKeys()
    {
        Trs80Machine trs = CreateDemo();
        Run(trs, 100_000);
        Assert.Equal(Banner, trs.Video.ReadText());

        Type(trs, "hello, 0123456789:;-./@ xyz");

        Assert.Equal(Banner + "\nHELLO, 0123456789:;-./@ XYZ", trs.Video.ReadText());
    }

    [Fact]
    public void LeftArrowAndBackspaceKey_ShouldEraseTheLastCharacter()
    {
        Trs80Machine trs = CreateDemo();
        Run(trs, 100_000);

        Type(trs, $"ABCD\b{Trs80Keyboard.ArrowLeft}\rE");

        Assert.Equal(Banner + "\nAB\nE", trs.Video.ReadText());
    }

    [Fact]
    public void ResetButton_ShouldRaiseNmi_KeepingRam()
    {
        Trs80Machine trs = CreateDemo();
        Run(trs, 100_000);
        trs.Machine.Bus.Write(0x7000, 0x42);
        Type(trs, "Q");

        trs.PressResetButton();
        Run(trs, 100_000);
        Type(trs, "Z");

        // The demo restarted: it typed over the old line from its start.
        Assert.Equal(Banner + "\nZ", trs.Video.ReadText());
        Assert.Equal(0x42, trs.Machine.Bus.Read(0x7000));
    }

    [Theory]
    [InlineData('A', 0, 1, false)]
    [InlineData('H', 1, 0, false)]
    [InlineData('Z', 3, 2, false)]
    [InlineData('@', 0, 0, false)]
    [InlineData('7', 4, 7, false)]
    [InlineData('\r', 6, 0, false)]
    [InlineData('\f', 6, 1, false)]   // CLEAR
    [InlineData('\u001B', 6, 2, false)] // BREAK
    [InlineData('\b', 6, 5, false)]   // backspace is the left arrow, not CLEAR
    [InlineData(' ', 6, 7, false)]
    [InlineData('"', 4, 2, true)]
    [InlineData('?', 5, 7, true)]
    public void Keyboard_ShouldPressTheOriginalMatrixPosition(char key, int row, int bit, bool shift)
    {
        Trs80Keyboard keyboard = new();
        Assert.True(keyboard.TryEnqueueInput(key));

        keyboard.Advance(1);

        for (int other = 0; other < 8; other++)
        {
            int expected = (other == row ? 1 << bit : 0) | (shift && other == 7 ? 1 : 0);
            Assert.Equal(expected, keyboard.Read(1u << other));
        }
    }

    [Fact]
    public void Keyboard_ShouldRefuseUnknownKeysAndOverflow()
    {
        Trs80Keyboard keyboard = new();
        Assert.False(keyboard.TryEnqueueInput('{'));
        for (int i = 0; i < Trs80Keyboard.Capacity; i++)
        {
            Assert.True(keyboard.TryEnqueueInput('A'));
        }

        Assert.False(keyboard.TryEnqueueInput('A'));
    }

    [Fact]
    public void Keyboard_ShouldBeMirroredInItsAddressRange()
    {
        Trs80Machine trs = CreateDemo();
        trs.Keyboard.SetKey(0, 1, true);

        Assert.Equal(2, trs.Machine.Bus.Read(0x3801));
        Assert.Equal(2, trs.Machine.Bus.Read(0x3901));
        Assert.Equal(0, trs.Machine.Bus.Read(0x3802));
    }

    [Fact]
    public void Video_ThirtyTwoColumnMode_ShouldShowEverySecondByte()
    {
        Trs80Machine trs = CreateDemo();
        byte[] text = "A-B-C-"u8.ToArray();
        for (int i = 0; i < text.Length; i++)
        {
            trs.Video.Write((uint)i, text[i]);
        }

        trs.Video.Write(64, (byte)'D'); // first cell of the second row

        trs.Cassette.Write(0x08);

        Assert.Equal(32, trs.Video.Columns);
        Assert.Equal("ABC\nD", trs.Video.ReadText());
        trs.Cassette.Write(0x00);
        Assert.Equal("A-B-C-\nD", trs.Video.ReadText());
    }

    [Fact]
    public void Video_ShouldIgnoreOutOfRangeAccessAndTrackRealChanges()
    {
        Trs80Video video = new();
        long version = video.FrameVersion;

        video.Write(1024, (byte)'X');
        video.Write(0, (byte)' ');

        Assert.Equal(0xFF, video.Read(1024));
        Assert.Equal(version, video.FrameVersion);
        video.Write(0, 0xBF);
        Assert.Equal(0xBF, video.Read(0));
        Assert.True(video.FrameVersion > version);
        Assert.Throws<ArgumentException>(() => video.CopyVisibleCells(new byte[512]));
        Assert.Throws<ArgumentException>(() => video.Load(new byte[10]));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(16)]
    [InlineData(48)]
    public void RamSize_ShouldEndWhereTheMemoryEnds(int ramKb)
    {
        Trs80Machine trs = Trs80Machine.Create(Trs80DemoRom.Create(), ramKb);
        int last = 0x4000 + (ramKb * 1024) - 1;

        trs.Machine.Bus.Write((uint)last, 0x42);

        Assert.Equal(0x42, trs.Machine.Bus.Read((uint)last));
        if (last < 0xFFFF)
        {
            trs.Machine.Bus.Write((uint)last + 1, 0x42);
            Assert.NotEqual(0x42, trs.Machine.Bus.Read((uint)last + 1));
        }
    }

    [Fact]
    public void Create_ShouldRejectWrongRomAndRamSizes()
    {
        Assert.Throws<ArgumentException>(() => Trs80Machine.Create(new byte[0x2000]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Trs80Machine.Create(Trs80DemoRom.Create(), 8));
    }

    [Fact]
    public void ExpansionInterface_ShouldRaiseTheFortyHertzInterruptUntilTheLatchIsRead()
    {
        Trs80ExpansionInterface disk = new();
        disk.Advance((Trs80Machine.ClockHz / 40) - 1);
        Assert.False(disk.InterruptRequest);

        disk.Advance(1);

        Assert.True(disk.InterruptRequest);
        Assert.Equal(0x80, disk.Read(0) & 0x80);
        Assert.False(disk.InterruptRequest);
        Assert.Equal(0, disk.Read(0));
    }

    [Theory]
    [InlineData(0x01, 0)]
    [InlineData(0x02, 1)]
    [InlineData(0x04, 2)]
    [InlineData(0x08, 3)]
    [InlineData(0x03, 1)]
    public void ExpansionInterface_DriveSelectLatchShouldBeABitMask(int value, int drive)
    {
        Trs80ExpansionInterface disk = new();

        disk.Write(1, (byte)value);

        Assert.Equal(drive, disk.Controller.SelectedDrive);
        Assert.True(disk.Controller.MotorOn);
        disk.Write(1, 0);
        Assert.False(disk.Controller.MotorOn);
    }

    [Fact]
    public void Disk_ShouldBeReadByAProgramThroughTheRegisters()
    {
        string path = Temp("dsk");
        try
        {
            byte[] image = new byte[FloppyFormats.Trs80Ssdd.ImageSize];
            image[0] = 0xA5;
            File.WriteAllBytes(path, image);
            Trs80Machine trs = Trs80Machine.Create(Rom(
            [
                0x3E, 0x01, 0x32, 0xE1, 0x37,             // select drive 0 (bit 0)
                0xAF, 0x32, 0xEE, 0x37, 0x32, 0xED, 0x37, // sector 0, track 0
                0x3E, 0x80, 0x32, 0xEC, 0x37,             // read sector
                0x3A, 0xEC, 0x37, 0xE6, 0x02, 0x28, 0xF9, // wait for DRQ
                0x3A, 0xEF, 0x37, 0x32, 0x00, 0x40, 0x76,
            ]));
            trs.Disk.Insert(path);

            Run(trs, 100_000);

            Assert.Equal(0xA5, trs.Machine.Bus.Read(0x4000));
            Assert.False(trs.Disk.Drive.IsWritable);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EmptyDrive_ShouldLetTheRomSkipTheDiskBoot()
    {
        // The Level II test at $0681: LD A,($37EC) / INC A / CP 2 / JP C,basic.
        Trs80Machine trs = Trs80Machine.Create(Rom(
        [
            0x3A, 0xEC, 0x37, 0x3C, 0xFE, 0x02,
            0x3E, (byte)'D', 0x30, 0x02,
            0x3E, (byte)'B',
            0x32, 0x00, 0x3C, 0x76,
        ]));

        Run(trs, 1_000);

        Assert.Equal((byte)'B', trs.Video.Read(0));
    }

    [Fact]
    public void Disk_ShouldRefuseImagesOfAnotherSize()
    {
        string path = Temp("dsk");
        try
        {
            File.WriteAllBytes(path, new byte[1000]);
            Assert.Throws<InvalidDataException>(() => new Trs80ExpansionInterface().Insert(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Dmk_ShouldReadSectorZeroAndRefuseBrokenFiles()
    {
        const int trackLength = 0x0CC0;
        string path = Temp("dmk");
        try
        {
            byte[] image = new byte[16 + (35 * trackLength)];
            image[1] = 35;
            image[2] = trackLength & 0xFF;
            image[3] = trackLength >> 8;
            image[4] = 0x50; // single sided, single density bytes stored once
            for (int track = 0; track < 35; track++)
            {
                int start = 16 + (track * trackLength);
                image[start + 1] = 0x01; // IDAM at $0100
                int id = start + 0x100;
                image[id] = 0xFE;
                image[id + 1] = (byte)track;
                image[id + 4] = 1;
                image[id + 7] = 0xFB;
                image[id + 8] = 0xA5;
            }

            File.WriteAllBytes(path, image);
            Assert.Equal(0xA5, DmkDiskImage.Open(path).ReadSector(0, 0, 0).Span[0]);
            Trs80ExpansionInterface disk = new();
            disk.Insert(path);
            disk.Advance(1);
            Assert.True(disk.Drive.HasDisk);
            Assert.False(disk.Drive.IsWritable);

            File.WriteAllBytes(path, image[..100]);
            Assert.Throws<InvalidDataException>(() => DmkDiskImage.Open(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void CassettePort_ShouldLatchControlBitsAndSetTheInputFlipFlopOnARisingEdge()
    {
        Trs80CassettePort cassette = new();
        bool wide = false;
        cassette.WideCharactersChanged = value => wide = value;

        cassette.Write(0x0D);
        Assert.True(cassette.Deck.MotorOn);
        Assert.True(wide);

        cassette.SetTapeInput(true);
        cassette.SetTapeInput(false);
        Assert.Equal(0x80, cassette.Read()); // the short pulse is remembered
        cassette.Write(0x04);
        Assert.Equal(0x00, cassette.Read());
    }

    [Fact]
    public void CassetteProgram_ShouldRecordPulsesThatReadBack()
    {
        // OUT ($FF),A puts A on A8-A15; only A0-A7 are decoded. CSAVE writes 05/06/04 for each pulse.
        byte[] writer =
        [
            0x3E, 0x04, 0xD3, 0xFF, 0x0E, 0x20,             // motor on, 32 pulses
            0x3E, 0x05, 0xD3, 0xFF, 0x06, 0x20, 0x10, 0xFE, // high
            0x3E, 0x06, 0xD3, 0xFF, 0x06, 0x20, 0x10, 0xFE, // low
            0x3E, 0x04, 0xD3, 0xFF, 0x06, 0xFF, 0x10, 0xFE, // gap
            0x0D, 0x20, 0xE5,                               // DEC C / JR NZ
            0x3E, 0x00, 0xD3, 0xFF, 0x76,
        ];
        byte[] reader =
        [
            0x3E, 0x04, 0xD3, 0xFF, 0x0E, 0x00,
            0xDB, 0xFF, 0x17, 0x30, 0xFB,       // IN A,($FF) / RLA / JR NC
            0x0C, 0x3E, 0x04, 0xD3, 0xFF,       // count it and clear the flip-flop
            0x79, 0xFE, 0x20, 0x20, 0xF1,
            0x79, 0x32, 0x00, 0x40, 0x76,
        ];
        string path = Temp("wav");
        try
        {
            Trs80Machine recorder = Trs80Machine.Create(Rom(writer));
            recorder.Cassette.Deck.Insert(path, writable: true);
            recorder.Cassette.Deck.Record();
            Run(recorder, 1_000_000);
            recorder.Cassette.Deck.Stop();
            Assert.True(new FileInfo(path).Length > 1000);

            Trs80Machine player = Trs80Machine.Create(Rom(reader));
            player.Cassette.Deck.Insert(path, writable: false);
            player.Cassette.Deck.Play();
            Run(player, 1_000_000);

            Assert.Equal(32, player.Machine.Bus.Read(0x4000));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ResetButton_ShouldNotStopTheRecorder()
    {
        string path = Temp("wav");
        try
        {
            Trs80Machine trs = CreateDemo();
            trs.Cassette.Deck.Insert(path, writable: true);
            trs.Cassette.Deck.Record();

            trs.PressResetButton();
            Run(trs, 10_000);

            Assert.Equal(CassetteMode.Recording, trs.Cassette.Deck.Mode);
            trs.Cassette.Deck.Stop();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Peek_ShouldNotAcknowledgeTheClockInterrupt()
    {
        Trs80Machine trs = CreateDemo();
        Run(trs, 100_000);

        Assert.Equal(0xFF, trs.Peek(0x37E0));

        Assert.True(trs.Disk.InterruptRequest);
    }

    [LocalLevel2Fact]
    public void Level2Rom_ShouldBootToBasicAndEvaluate()
    {
        Trs80Machine trs = Trs80Machine.Create(File.ReadAllBytes(LocalLevel2FactAttribute.Find()!));
        Run(trs, 3_000_000);
        Type(trs, "\r"); // "MEMORY SIZE?"
        Run(trs, 3_000_000);

        Type(trs, "PRINT 6*7\r", 300_000);
        Run(trs, 2_000_000);

        Assert.Contains("READY", trs.Video.ReadText(), StringComparison.Ordinal);
        Assert.Contains("42", trs.Video.ReadText(), StringComparison.Ordinal);
    }

    internal static void Run(Trs80Machine trs, long cycles) => trs.Machine.Run(cycles, CancellationToken.None);

    private static void Type(Trs80Machine trs, string text, long cyclesPerKey = 200_000)
    {
        foreach (char key in text)
        {
            Assert.True(trs.Keyboard.TryEnqueueInput(key));
            Run(trs, cyclesPerKey);
        }
    }

    private static Trs80Machine CreateDemo() => Trs80Machine.Create(Trs80DemoRom.Create());

    private static byte[] Rom(byte[] program)
    {
        byte[] rom = new byte[Trs80Machine.RomLength];
        Array.Fill(rom, (byte)0xFF);
        program.CopyTo(rom, 0);
        return rom;
    }

    private static string Temp(string extension) => Path.Combine(Path.GetTempPath(), $"trs80-{Guid.NewGuid():N}.{extension}");
}

/// <summary>Skipped unless the user has put the ROM in the ignored <c>roms/trs80-model-1</c> folder.</summary>
public sealed class LocalLevel2FactAttribute : FactAttribute
{
    public LocalLevel2FactAttribute()
    {
        if (Find() is null)
        {
            Skip = "Local ROM required: roms/trs80-model-1/trs80-level2.rom";
        }
    }

    public static string? Find()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "trs80-model-1", "trs80-level2.rom");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
