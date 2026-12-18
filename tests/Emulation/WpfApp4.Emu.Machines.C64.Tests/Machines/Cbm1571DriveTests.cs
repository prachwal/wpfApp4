using System.Diagnostics;
using WpfApp4.Emu.Devices.Cia;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Machines.Commodore;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Machines;

public sealed class Cbm1571DriveTests(ITestOutputHelper output)
{
    [Fact]
    public void SensorInputsArePulledHighAndByteReadyRemainsLatchedUntilVia2Read()
    {
        byte[] rom = new byte[Cbm1571DriveMachine.RomSize];
        rom[0] = 0x4C;
        rom[1] = 0x00;
        rom[2] = 0x80;
        rom[0x7FFC] = 0x00;
        rom[0x7FFD] = 0x80;
        Cbm1571DriveMachine drive = new(rom);
        Assert.Equal(0xFF, drive.Read(0x1801));

        drive.LoadD64(new D64Image(new byte[174848]));
        drive.Write(0x1C02, 0x04);
        drive.Write(0x1C00, 0x04);
        drive.Advance(Cbm1541DiskMechanics.SpinUpApproximationCycles + 1000);
        Assert.Equal(0, drive.Read(0x1801) & 0x80);
        _ = drive.Read(0x1C01);
        Assert.Equal(0x80, drive.Read(0x1801) & 0x80);
    }

    private static byte[] Rom()
    {
        byte[] rom = new byte[Cbm1571DriveMachine.RomSize];
        // Set VIA1 DDRA and select side 1 and the 2 MHz clock, then loop.
        byte[] code = [0xA9, 0xFF, 0x8D, 0x03, 0x18, 0xA9, 0x24, 0x8D, 0x01, 0x18, 0x4C, 0x0A, 0x80];
        code.CopyTo(rom, 0);
        rom[0x7FFC] = 0x00; rom[0x7FFD] = 0x80;
        return rom;
    }

    [Fact]
    public void Cpu_MapsRomRamAndVia_AndSwitchesClockAndSide()
    {
        Cbm1571DriveMachine drive = new(Rom(), 2_000_000);
        drive.Write(0x0010, 0x42);
        Assert.Equal(0x42, drive.Read(0x0810));
        Assert.Equal(0xA9, drive.Read(0x8000));
        drive.Advance(200);
        Assert.Equal(100, drive.TotalDriveCycles);
        Assert.True(drive.FastClock);
        Assert.Equal(1, drive.SelectedSide);
        Assert.Equal(0x24, drive.Read(0x1801) & 0x24);
    }

    [Fact]
    public void D71_EncodesBothSidesWithLogicalTrackHeaders_AndFlushesModifiedSectors()
    {
        D71Image image = new(new byte[349_696]);
        byte[] sector = new byte[256];
        sector[0] = 0x42;
        image.WriteSector(36, 0, sector);
        Cbm1571DriveMachine drive = new(Rom());
        drive.LoadD71(image, writeProtected: false);
        drive.Write(0x1803, 0xFF);
        drive.Write(0x1801, 0x04);
        // Move from track 18 to track 1 using the stepper phases.
        drive.Write(0x1C02, 0x03);
        for (int i = 0; i < 34; i++) drive.Write(0x1C00, (byte)((3 - i) & 3));
        Assert.Equal(0, drive.DiskMechanics.HeadPosition);
        byte[][] decoded = Commodore1541TrackCodec.DecodeTrackSectors(drive.DiskMechanics.CurrentTrack!.Data.Span, 1, 36);
        Assert.Equal(0x42, decoded[0][0]);

        // Replace the track by writing a valid, newly encoded sector stream through the head.
        sector[0] = 0x99;
        image.WriteSector(36, 0, sector);
        byte[] updated = Commodore1541TrackCodec.EncodeTrack(image.SideImage(1), 1, 36, image.DiskId);
        Commodore1541Track track = drive.DiskMechanics.CurrentTrack!;
        for (int i = 0; i < updated.Length * 8; i++) track.WriteBit((updated[i >> 3] & (0x80 >> (i & 7))) != 0);
        D71Image destination = new(new byte[349_696]);
        drive.FlushD71(destination);
        Assert.Equal(0x99, destination.ReadSector(36, 0).Span[0]);
    }

    [Fact]
    public void State_RestoresCpuMemoryMechanicsAndSerialDirection()
    {
        Cbm1571DriveMachine drive = new(Rom());
        drive.LoadD71(new D71Image(new byte[349_696]), writeProtected: false);
        drive.Advance(100);
        drive.Write(0x0010, 0x42);
        Cbm1571DriveState saved = drive.CaptureState();
        drive.Write(0x0010, 0x99);
        drive.EjectDisk();
        drive.Reset();
        drive.RestoreState(saved);
        Assert.Equal(0x42, drive.Read(0x0010));
        Assert.True(drive.FastClock);
        Assert.Equal(1, drive.SelectedSide);
        Assert.Equal(168, drive.DiskMechanics.Tracks.Count);
        Assert.Equal(100, drive.TotalDriveCycles);
    }

    [Fact]
    public void IecAndBurstBindings_DetachWithoutLeavingPhysicalEndpoints()
    {
        Cbm1571DriveMachine drive = new(Rom());
        CbmIecBus bus = new();
        Cia6526 host = new();
        using (Cbm1541IecBinding iec = new(drive.Via1, bus))
        using (Cbm1571BurstBinding burst = new(host, drive, () => false))
        {
            Assert.True(bus.IsLineLevelMode);
            drive.Write(0x1803, 0xFF);
            drive.Write(0x1801, 0x02);
            burst.Synchronize();
        }
        bus.DisableLineLevelMode();
        Assert.False(bus.IsLineLevelMode);
    }

    [Fact]
    public void BurstDirectionChange_DoesNotClockAnExtraBit()
    {
        Cbm1571DriveMachine drive = new(Rom());
        Cia6526 host = new();
        bool hostOutput = false;
        using Cbm1571BurstBinding binding = new(host, drive, () => hostOutput);
        host.Write(4, 2); host.Write(5, 0); host.Write(14, 0x51); host.Write(12, 0xA5);
        for (int i = 0; i < 20 && !host.CntOutputLevel; i++) host.Tick();
        Assert.True(host.CntOutputLevel);

        hostOutput = true;
        binding.Synchronize();
        Assert.Equal(0, drive.Cia.CaptureState().SerialBitsIn);
    }

    [Fact]
    public void BurstBinding_ShiftsBytesInBothDirections()
    {
        Cbm1571DriveMachine drive = new(Rom());
        Cia6526 host = new();
        bool hostOutput = false;
        using Cbm1571BurstBinding binding = new(host, drive, () => hostOutput);
        host.Write(4, 2); host.Write(5, 0); host.Write(14, 0x51); host.Write(12, 0xA5);
        for (int i = 0; i < 200; i++) host.Tick();
        Assert.NotEqual(0xA5, drive.Cia.SerialData);
        hostOutput = true; binding.Synchronize();
        host.Write(12, 0xA5);
        for (int i = 0; i < 200; i++) host.Tick();
        Assert.Equal(0xA5, drive.Cia.SerialData);

        drive.Write(0x1803, 0x02); drive.Write(0x1801, 0x02);
        drive.Cia.Write(4, 2); drive.Cia.Write(5, 0); drive.Cia.Write(14, 0x51); drive.Cia.Write(12, 0x3C);
        for (int i = 0; i < 200; i++) drive.Cia.Tick();
        Assert.NotEqual(0x3C, host.SerialData);
        hostOutput = false; binding.Synchronize();
        drive.Cia.Write(12, 0x3C);
        host.Write(14, 0);
        for (int i = 0; i < 200; i++) drive.Cia.Tick();
        Assert.Equal(0x3C, host.SerialData);
    }

    [Fact]
    public void MfmController_SeeksTheSharedHeadAndReadsAByte()
    {
        Cbm1571DriveMachine drive = new(Rom());
        drive.LoadMfm(new TestMfmDisk());
        drive.Advance(100); // let firmware select the side and clock before issuing the command
        drive.Write(0x1C02, 0x04);
        drive.Write(0x1C00, 0x04); // motor
        drive.Write(0x2000, 0x00); // restore to track zero
        drive.Advance(200_000);
        Assert.Equal(0, drive.MfmController.HeadTrack);
        Assert.Equal(0, drive.DiskMechanics.HeadPosition);
        drive.Write(0x2002, 1);
        drive.Write(0x2000, 0x80); // read sector
        for (int i = 0; i < 10_000 && !drive.MfmController.Drq; i++) drive.Advance(1);
        Assert.True(drive.MfmController.Drq);
        Assert.Equal(0x5A, drive.Read(0x2003));
    }

    private sealed class TestMfmDisk : IDiskImage
    {
        public int Tracks => 40;
        public int Sides => 2;
        public int SectorsPerTrack => 10;
        public int SectorSize => 512;
        public bool IsWritable => false;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector)
        {
            byte[] data = new byte[512];
            data[0] = 0x5A;
            return data;
        }
        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) => throw new InvalidOperationException();
    }

    [Fact]
    public void Advance_BestOfFive_ReportsDriveThroughputAndAllocations()
    {
        Cbm1571DriveMachine drive = new(Rom());
        drive.Advance(100_000);
        long bestTicks = long.MaxValue, bestAlloc = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            drive.Reset();
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            drive.Advance(1_000_000);
            long elapsed = Stopwatch.GetTimestamp() - start;
            bestTicks = Math.Min(bestTicks, elapsed);
            bestAlloc = Math.Min(bestAlloc, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.Equal(1_000_000, drive.TotalDriveCycles);
        }
        double milliseconds = bestTicks * 1000.0 / Stopwatch.Frequency;
        output.WriteLine($"1571 1M cycles, 2 MHz CPU: {milliseconds:F2} ms, {bestAlloc} B");
    }
}
