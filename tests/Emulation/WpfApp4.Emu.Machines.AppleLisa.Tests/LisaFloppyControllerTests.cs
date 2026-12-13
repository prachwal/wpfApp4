using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.AppleLisa;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

/// <summary>
/// The command block of the floppy controller, exercised without the boot ROM: every (GOBYTE, FUNCTION) pair the ROM and
/// the BLU boot block use, the GOBYTE handshake, ERRSTAT, the FDIR line on PB4 of the keyboard VIA and the 524-byte buffer.
/// </summary>
public sealed class LisaFloppyControllerTests(ITestOutputHelper output)
{
    private static byte[] NewRam() => new byte[0x400];

    /// <summary>Fills one block of the image with a recognisable pattern; the block index is the image position.</summary>
    private static void FillBlock(LisaDiskImage image, int block, byte tag, byte data)
    {
        byte[] tagBytes = new byte[LisaDiskImage.TagBytes];
        byte[] dataBytes = new byte[LisaDiskImage.SectorBytes];
        tagBytes.AsSpan().Fill(tag);
        dataBytes.AsSpan().Fill(data);
        Assert.True(image.SetSector(block / (LisaDiskImage.Sides * LisaDiskImage.SectorsPerTrack),
            block / LisaDiskImage.SectorsPerTrack % LisaDiskImage.Sides, block % LisaDiskImage.SectorsPerTrack, tagBytes, dataBytes));
    }

    /// <summary>Runs one command the way the 68000 does: parameters first, then GOBYTE with bit 7 set.</summary>
    private static byte Command(LisaFloppyController controller, byte[] ram, byte gobyte, byte function)
    {
        ram[LisaFloppyController.FunctionOffset] = function;
        ram[LisaFloppyController.GobyteOffset] = gobyte;
        controller.Run();
        Assert.Equal(0x00, ram[LisaFloppyController.GobyteOffset]); // the controller always releases the handshake
        return ram[LisaFloppyController.ErrStatOffset];
    }

    private static byte ReadBlock(LisaFloppyController controller, byte[] ram, byte track, byte sector)
    {
        ram[LisaFloppyController.TrackOffset] = track;
        ram[LisaFloppyController.SectorOffset] = sector;
        ram[LisaFloppyController.SideOffset] = 0x00;
        ram[LisaFloppyController.DriveOffset] = 0x00;
        return Command(controller, ram, 0x81, 0x00);
    }

    [Fact]
    public void ReadFillsTheBufferAndRaisesFdir()
    {
        byte[] ram = NewRam();
        LisaDiskImage disk = LisaDiskImage.Blank("test");
        FillBlock(disk, 0, tag: 0x11, data: 0xA5);
        LisaFloppyController controller = new(ram);

        Assert.True(controller.Insert(disk));
        Assert.Equal(LisaFloppyController.NoError, Command(controller, ram, 0x86, 0x08)); // drive enable
        Assert.False(controller.Fdir); // the prime command never interrupts the 68000

        Assert.Equal(LisaFloppyController.NoError, ReadBlock(controller, ram, track: 0, sector: 0));
        Assert.True(controller.Fdir);
        Assert.Equal(1, controller.SectorsRead);
        Assert.Equal(0xFF, ram[LisaFloppyController.ClearMaskOffset]); // the mask the 6504 hands back for the $85 clear
        for (int i = 0; i < LisaDiskImage.TagBytes; i++) Assert.Equal(0x11, ram[LisaFloppyController.TagOffset + i]);
        for (int i = 0; i < LisaDiskImage.SectorBytes; i++) Assert.Equal(0xA5, ram[LisaFloppyController.DataOffset + i]);
    }

    /// <summary>The hot path in numbers: a command copies two spans and touches no managed allocation.</summary>
    [Fact]
    public void TheCommandPathAllocatesNothingPerSector()
    {
        byte[] ram = NewRam();
        LisaFloppyController controller = new(ram);
        Assert.True(controller.Insert(LisaDiskImage.Blank("test")));
        _ = Command(controller, ram, 0x86, 0x08);
        for (int warm = 0; warm < 10; warm++) _ = ReadBlock(controller, ram, 0, 0);

        long best = long.MaxValue;
        long bestAllocated = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 10_000; i++)
            {
                ram[LisaFloppyController.FunctionOffset] = 0x00;
                ram[LisaFloppyController.GobyteOffset] = 0x81;
                controller.Run();
            }
            long elapsed = Stopwatch.GetTimestamp() - start;
            // The best pass is the one measured once the JIT and the collector have settled: a suite running many machines in
            // parallel allocates on other threads and can disturb a single pass.
            bestAllocated = Math.Min(bestAllocated, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, elapsed);
        }

        Assert.Equal(0, bestAllocated);
        output.WriteLine($"best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds * 1000 / 10_000:F3} us per 524-byte read, 0 B allocated");
    }

    [Fact]
    public void EveryZonedBlockRoundTripsThroughItsTrackAndSector()
    {
        byte[] ram = NewRam();
        LisaDiskImage disk = LisaDiskImage.Blank("test");
        LisaFloppyController controller = new(ram);
        Assert.True(controller.Insert(disk));
        _ = Command(controller, ram, 0x86, 0x08);

        // The eight zones of the 5.25" map the boot ROM selects while $C031 bit 7 is clear: 22, 21, 20, 19, 18, 17, 16, 15
        // sectors on tracks 0-3, 4-10, 11-16, 17-22, 23-28, 29-34, 35-41 and 42-45.
        byte[] sectorsPerTrack = [22, 21, 20, 19, 18, 17, 16, 15];
        int[] firstTrack = [0, 4, 11, 17, 23, 29, 35, 42];
        int block = 0;
        for (int zone = 0; zone < sectorsPerTrack.Length; zone++)
        {
            int tracks = zone == sectorsPerTrack.Length - 1 ? 4 : firstTrack[zone + 1] - firstTrack[zone];
            for (int track = firstTrack[zone]; track < firstTrack[zone] + tracks; track++)
            {
                for (int sector = 0; sector < sectorsPerTrack[zone]; sector++, block++)
                {
                    if (block % 97 != 0 && block != LisaDiskImage.SectorCount - 1) continue; // a spread of blocks, not 800 reads
                    byte data = (byte)(block & 0xFF);
                    FillBlock(disk, block, tag: (byte)~data, data);
                    Assert.Equal(LisaFloppyController.NoError, ReadBlock(controller, ram, (byte)track, (byte)sector));
                    Assert.Equal(data, ram[LisaFloppyController.DataOffset]);
                    Assert.Equal((byte)~data, ram[LisaFloppyController.TagOffset + 11]);
                }
            }
        }

        Assert.Equal(851, block); // the zone map covers 851 blocks: 46 tracks of the 5.25" medium
    }

    [Fact]
    public void ClearInterruptDropsFdirAndAnEmptyMaskIsRefused()
    {
        byte[] ram = NewRam();
        LisaFloppyController controller = new(ram);
        Assert.True(controller.Insert(LisaDiskImage.Blank("test")));
        _ = Command(controller, ram, 0x86, 0x08);
        _ = ReadBlock(controller, ram, 0, 0);
        Assert.True(controller.Fdir);

        Assert.Equal(LisaFloppyController.NoError, Command(controller, ram, 0x85, 0xFF));
        Assert.False(controller.Fdir); // what $FE1E86 waits for
        Assert.Equal(LisaFloppyController.NoError, ram[LisaFloppyController.ErrStatOffset]);

        Assert.Equal(LisaFloppyController.InvalidClearMask, Command(controller, ram, 0x85, 0x00));
    }

    [Fact]
    public void MissingDriveEnableAndMissingDiskHaveTheirOwnErrStat()
    {
        byte[] ram = NewRam();
        LisaFloppyController controller = new(ram);

        Assert.Equal(LisaFloppyController.DriveNotEnabled, ReadBlock(controller, ram, 0, 0)); // nothing primed the drive yet
        _ = Command(controller, ram, 0x86, 0x08);
        Assert.Equal(LisaFloppyController.NoDisk, ReadBlock(controller, ram, 0, 0));
        Assert.True(controller.Fdir); // an error still interrupts: the ROM reads ERRSTAT after FDIR
        Assert.Equal(0, controller.SectorsRead);

        Assert.True(controller.Insert(LisaDiskImage.Blank("test")));
        Assert.Equal(LisaFloppyController.NoError, ReadBlock(controller, ram, 0, 0));
        Assert.Equal(1, controller.SectorsRead);

        Assert.NotNull(controller.Eject());
        Assert.Equal(LisaFloppyController.NoDisk, ReadBlock(controller, ram, 0, 0));
    }

    [Fact]
    public void BadAddressingIsReportedBeforeTheMediumIsRead()
    {
        byte[] ram = NewRam();
        LisaFloppyController controller = new(ram);
        Assert.True(controller.Insert(LisaDiskImage.Blank("test")));
        _ = Command(controller, ram, 0x86, 0x08);

        ram[LisaFloppyController.DriveOffset] = 0x40;
        Assert.Equal(LisaFloppyController.InvalidDrive, Command(controller, ram, 0x81, 0x00));
        ram[LisaFloppyController.DriveOffset] = 0x00;

        ram[LisaFloppyController.SideOffset] = 0x10; // SIDE bit 4 = the second side, which this medium does not have
        Assert.Equal(LisaFloppyController.InvalidSide, Command(controller, ram, 0x81, 0x00));
        ram[LisaFloppyController.SideOffset] = 0x00;

        Assert.Equal(LisaFloppyController.InvalidTrack, ReadBlock(controller, ram, track: 46, sector: 0));
        Assert.Equal(LisaFloppyController.InvalidSector, ReadBlock(controller, ram, track: 0, sector: 22));
        // The map runs to block 850 while a 400K medium holds 800, so track 42 sector 8 (the last block) reads and the
        // block after it does not.
        Assert.Equal(LisaFloppyController.NoError, ReadBlock(controller, ram, track: 42, sector: 8));
        Assert.Equal(LisaFloppyController.UnableToRead, ReadBlock(controller, ram, track: 42, sector: 9));
        Assert.Equal(LisaFloppyController.UnableToRead, ReadBlock(controller, ram, track: 45, sector: 14));
        Assert.Equal(1, controller.SectorsRead);
    }

    [Fact]
    public void WriteStoresTheBufferAndWriteProtectIsRefused()
    {
        byte[] ram = NewRam();
        LisaDiskImage disk = LisaDiskImage.Blank("test");
        LisaFloppyController controller = new(ram);
        Assert.True(controller.Insert(disk));
        _ = Command(controller, ram, 0x86, 0x08);
        ram[LisaFloppyController.TagOffset] = 0x5A;
        ram[LisaFloppyController.DataOffset] = 0x3C;

        ram[LisaFloppyController.TrackOffset] = 0;
        ram[LisaFloppyController.SectorOffset] = 1;
        Assert.Equal(LisaFloppyController.NoError, Command(controller, ram, 0x81, 0x01));
        Assert.Equal(0x3C, disk.GetSectorData(1)[0]);
        Assert.Equal(0x5A, disk.GetSectorTag(1)[0]);
        Assert.True(disk.Dirty);

        disk.WriteProtected = true;
        ram[LisaFloppyController.DataOffset] = 0xEE;
        Assert.Equal(LisaFloppyController.WriteProtected, Command(controller, ram, 0x81, 0x01));
        Assert.Equal(0x3C, disk.GetSectorData(1)[0]); // untouched
    }

    [Fact]
    public void UnclampVerifyAndTheSilentCommands()
    {
        byte[] ram = NewRam();
        LisaFloppyController controller = new(ram);

        Assert.Equal(LisaFloppyController.NoError, Command(controller, ram, 0x87, 0x88)); // the panel's FDC init
        Assert.False(controller.Fdir);
        Assert.Equal(LisaFloppyController.NoError, Command(controller, ram, 0x89, 0x00)); // self test
        Assert.False(controller.Fdir);
        Assert.Equal(LisaFloppyController.NoDisk, Command(controller, ram, 0x81, 0x02)); // unclamp without a medium

        Assert.True(controller.Insert(LisaDiskImage.Blank("test")));
        _ = Command(controller, ram, 0x86, 0x08);
        Assert.Equal(LisaFloppyController.NoError, Command(controller, ram, 0x81, 0x02));
        Assert.True(controller.Fdir);

        _ = Command(controller, ram, 0x85, 0xFF);
        ram[LisaFloppyController.TrackOffset] = 0;
        ram[LisaFloppyController.SectorOffset] = 3;
        Assert.Equal(LisaFloppyController.NoError, Command(controller, ram, 0x81, 0x04)); // verify
        Assert.True(controller.Fdir);
        Assert.Equal(0, controller.SectorsRead); // a verify moves no data into the buffer
    }

    [Fact]
    public void FormatAndUnknownCommandsNeverDeadlockTheHandshake()
    {
        byte[] ram = NewRam();
        LisaFloppyController controller = new(ram);
        Assert.True(controller.Insert(LisaDiskImage.Blank("test")));
        _ = Command(controller, ram, 0x86, 0x08);

        Assert.Equal(LisaFloppyController.InvalidCommand, Command(controller, ram, 0x81, 0x03)); // format
        Assert.Equal(LisaFloppyController.InvalidCommand, Command(controller, ram, 0x81, 0x05)); // format track
        Assert.Equal(LisaFloppyController.InvalidCommand, Command(controller, ram, 0x81, 0x06)); // verify track

        _ = Command(controller, ram, 0x85, 0xFF); // FDIR latches until the 68000 clears it
        ram[LisaFloppyController.GobyteOffset] = 0x90; // a command this model does not know
        controller.Run();
        Assert.Equal(0x00, ram[LisaFloppyController.GobyteOffset]);
        Assert.False(controller.Fdir);
    }

    [Fact]
    public void ControllerStateIsPartOfTheMachineSnapshot()
    {
        byte[] rom = new byte[0x4000];
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], rom);
        Assert.True(machine.Bus.Floppy.Insert(LisaDiskImage.Blank("test")));
        machine.Bus.WriteByte(0x00FC_C003, 0x08, M68kFunctionCode.SupervisorData); // FUNCTION = drive 0
        machine.Bus.WriteByte(0x00FC_C001, 0x86, M68kFunctionCode.SupervisorData); // GOBYTE = prime
        machine.Bus.WriteByte(0x00FC_C003, 0x00, M68kFunctionCode.SupervisorData); // FUNCTION = read
        machine.Bus.WriteByte(0x00FC_C001, 0x81, M68kFunctionCode.SupervisorData); // GOBYTE = read block 0
        Assert.True(machine.Bus.Floppy.Fdir);
        Assert.Equal(0x10, machine.Bus.CopsVia.PortBInput & 0x10); // FDIR is PB4, and the ROM polls it high
        Assert.Equal(1, machine.Bus.Floppy.SectorsRead);

        AppleLisaMachineSnapshot saved = machine.Capture();
        machine.Reset();
        Assert.False(machine.Bus.Floppy.Fdir);
        Assert.Equal(0x00, machine.Bus.CopsVia.PortBInput & 0x10);
        Assert.True(machine.Bus.Floppy.DiskInserted); // the medium survives a reset

        machine.Restore(saved);
        Assert.True(machine.Bus.Floppy.Fdir);
        Assert.Equal(0x10, machine.Bus.CopsVia.PortBInput & 0x10);
        Assert.Equal(1, machine.Bus.Floppy.SectorsRead);
        Assert.Equal(0x00, machine.Bus.ReadByte(0x00FC_C001, M68kFunctionCode.SupervisorData)); // GOBYTE stays cleared
    }

    [Fact]
    public void FormatTrackFormatDiskAndGoAwayCompleteWithNoError()
    {
        byte[] ram = NewRam();
        LisaDiskImage disk = LisaDiskImage.Blank("fmt");
        FillBlock(disk, 0, tag: 0xAA, data: 0x55);
        LisaFloppyController controller = new(ram);
        Assert.True(controller.Insert(disk));
        Assert.Equal(LisaFloppyController.NoError, Command(controller, ram, 0x86, 0x08));

        ram[LisaFloppyController.TrackOffset] = 0;
        ram[LisaFloppyController.SectorOffset] = 0;
        ram[LisaFloppyController.SideOffset] = 0;
        Assert.Equal(LisaFloppyController.NoError, Command(controller, ram, 0x81, 0x03)); // Format Track
        Assert.Equal(0x00, disk.GetSectorData(0)[0]);

        FillBlock(disk, 10, tag: 0xBB, data: 0x77);
        Assert.Equal(LisaFloppyController.NoError, Command(controller, ram, 0x81, 0x05)); // Format Disk
        Assert.Equal(0x00, disk.GetSectorData(10)[0]);

        Assert.Equal(LisaFloppyController.NoError, Command(controller, ram, 0x81, 0x06)); // Go Away
    }

    [Fact]
    public void BusTimeoutSetsStatusRegisterBitThreeLowUntilCleared()
    {
        AppleLisaBus bus = new(new byte[0x4000], 512 * 1024);
        Assert.Equal(0x08, bus.ReadByte(0x00FC_F801, M68kFunctionCode.SupervisorData) & 0x08);

        // Trigger a translation fault / bus error
        _ = bus.ReadByte(0x0000_0000, M68kFunctionCode.SupervisorData);
        // Set SETUP=false so Translate runs and fails on invalid segment
        bus.Mmu.SetSetup(false);
        _ = bus.ReadByte(0x0010_0000, M68kFunctionCode.SupervisorData);
        Assert.True(bus.ConsumeBusError());
        Assert.Equal(0x00, bus.ReadByte(0x00FC_F801, M68kFunctionCode.SupervisorData) & 0x08);

        // Clear via $FCE01E
        _ = bus.ReadByte(0x00FC_E01E, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x08, bus.ReadByte(0x00FC_F801, M68kFunctionCode.SupervisorData) & 0x08);
    }
}
