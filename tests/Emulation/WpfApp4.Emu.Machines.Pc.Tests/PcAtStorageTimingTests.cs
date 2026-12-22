using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcAtStorageTimingTests
{
    private const long Hz = 6_000_000;

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 5120)]
    public void FloppyDma_ChargesOnlyTransferredBytes(bool timed, long expected)
    {
        var bus = new AtBus(timedStorage: timed);
        bus.Fdc.Insert(0, new Floppy());
        bus.Out(0x0C, 0);
        bus.Out(0x04, 0); bus.Out(0x04, 0x20); // channel 2 address
        bus.Out(0x05, 0xFF); bus.Out(0x05, 1); // 512 bytes
        bus.Out(0x0B, 0x46); bus.Out(0x0A, 2);
        bus.Out(0x3F2, 0x1C);
        foreach (byte b in new byte[] { 0x46, 0, 0, 0, 1, 2, 1, 0x1B, 0xFF }) bus.Out(0x3F5, b);
        bus.Advance(100_000);
        Assert.Equal(0x5A, bus.Read(0x2000));
        Assert.Equal(expected, bus.TakeStallCycles(0));
        Assert.Equal(0, bus.TakeStallCycles(0));
    }

    [Fact]
    public void FloppyRotationAndTransfer_MatchNominalMeanAcrossIndexPhases()
    {
        long total = 0;
        const long revolution = Hz / 6;
        for (var i = 0; i < 15; i++)
        {
            var dma = new CountingDma();
            var fdc = new Fdc765(dma, () => { }, Hz, atCompatible: true, timedDrives: true);
            fdc.Insert(0, new Floppy());
            var phase = (2 * i + 1) * revolution / 30;
            fdc.Advance(phase);
            foreach (byte b in new byte[] { 0x46, 0, 0, 0, 1, 2, 1, 0x1B, 0xFF }) fdc.WriteData(b);
            var transfer = Hz * 512 * 8 / 500_000;
            var delay = revolution - phase + transfer;
            fdc.Advance(delay - 1);
            Assert.Equal(0, dma.Count);
            fdc.Advance(1);
            Assert.Equal(512, dma.Count);
            total += delay;
        }
        // 83.3 ms average rotational latency plus 8.192 ms data time.
        Assert.InRange(total / 15.0 / Hz * 1000, 91.4, 91.7);
    }

    [Fact]
    public void FloppySeek_WaitsBeforeTheNextSectorPasses()
    {
        var dma = new CountingDma();
        var fdc = new Fdc765(dma, () => { }, Hz, atCompatible: true, timedDrives: true);
        fdc.Insert(0, new Floppy());
        foreach (byte b in new byte[] { 0x46, 0, 1, 0, 4, 2, 4, 0x1B, 0xFF }) fdc.WriteData(b);
        // One-track seek takes 21 ms. Sector 4 starts 33.3 ms after index.
        var sectorStart = (Hz / 6) * 3 / 15;
        var transfer = Hz * 512 * 8 / 500_000;
        fdc.Advance(sectorStart + transfer - 1);
        Assert.Equal(0, dma.Count);
        fdc.Advance(1);
        Assert.Equal(512, dma.Count);
        Assert.Equal(1, fdc.Cylinder(0));
    }

    [Fact]
    public void MaskedFloppyDma_DoesNotChargeBusStalls()
    {
        var bus = new AtBus(timedStorage: true);
        bus.Fdc.Insert(0, new Floppy());
        bus.Out(0x3F2, 0x1C);
        foreach (byte b in new byte[] { 0x46, 0, 0, 0, 1, 2, 1, 0x1B, 0xFF }) bus.Out(0x3F5, b);
        bus.Advance(100_000);
        Assert.Equal(0, bus.TakeStallCycles(0));
        Assert.Equal(0x40, bus.In(0x3F5) & 0xC0); // abnormal termination
        Assert.Equal(0x10, bus.In(0x3F5)); // DMA overrun
    }

    [Fact]
    public void HardDisk_TimedReadAndWriteWaitForMediaAndResetCancels()
    {
        var disk = new HardDisk();
        var controller = new Wd1003Controller(timedDrives: true, cpuClockHz: Hz);
        controller.QueueMedia(disk);
        controller.Advance(0);
        Select(controller, 1);
        controller.Out(0x1F7, 0x20);
        Assert.Equal(0x90, controller.In(0x3F6));
        Assert.Equal(0, controller.InWord(0x1F0));
        controller.Advance(0); // arm at the instruction boundary
        const long transfer = 4_916;
        controller.Advance(transfer - 1);
        Assert.Equal(0x90, controller.In(0x3F6));
        controller.Advance(1);
        Assert.Equal(0x58, controller.In(0x3F6));
        Assert.Equal(0x0100, controller.InWord(0x1F0));
        for (var i = 1; i < 256; i++) controller.InWord(0x1F0);

        Select(controller, 1);
        controller.Out(0x1F7, 0x30);
        for (var i = 0; i < 256; i++) controller.OutWord(0x1F0, 0xBEEF);
        Assert.Equal(0x90, controller.In(0x3F6));
        Assert.Equal(0x00, disk.Data[0]);
        controller.Advance(0);
        controller.Advance(Hz * 60 / 3573);
        Assert.Equal(0x50, controller.In(0x3F6));
        Assert.Equal(0xEF, disk.Data[0]);

        Select(controller, 2);
        controller.Out(0x1F7, 0x20);
        controller.Reset();
        controller.Advance(Hz);
        Assert.Equal(0x50, controller.In(0x3F6));
    }

    [Fact]
    public void HardDisk_SeekAndRotationAreSeparateFromDataTransfer()
    {
        var controller = new Wd1003Controller(timedDrives: true, cpuClockHz: Hz);
        controller.QueueMedia(new HardDisk());
        controller.Advance(0);
        Select(controller, 1, cylinder: 1);
        controller.Out(0x1F7, 0x20);
        controller.Advance(0);
        var revolution = Hz * 60 / 3573;
        var seek = Hz * 2 / 1000;
        // The next sector 1 passes the head at the next index, after the seek.
        controller.Advance(revolution + 4915 - 1);
        Assert.Equal(0x90, controller.In(0x3F6));
        controller.Advance(2);
        Assert.True(seek < revolution);
        Assert.Equal(0x58, controller.In(0x3F6));
    }

    [Fact]
    public void HardDisk_RotationAndTransferMatchNominalMeanAcrossIndexPhases()
    {
        const long revolution = Hz * 60 / 3573;
        long total = 0;
        for (var i = 0; i < 17; i++)
        {
            var controller = new Wd1003Controller(timedDrives: true, cpuClockHz: Hz);
            controller.QueueMedia(new HardDisk());
            var phase = (2 * i + 1) * revolution / 34;
            controller.Advance(phase);
            Select(controller, 1);
            controller.Out(0x1F7, 0x20);
            controller.Advance(0);
            var delay = revolution - phase + 4916;
            controller.Advance(delay - 1);
            Assert.Equal(0x90, controller.In(0x3F6));
            controller.Advance(1);
            Assert.Equal(0x58, controller.In(0x3F6));
            total += delay;
        }
        // 8.4 ms average rotational latency plus 0.8192 ms data time.
        Assert.InRange(total / 17.0 / Hz * 1000, 9.20, 9.24);
    }

    [Fact]
    public void HardDisk_PendingTimedReadSurvivesSnapshot()
    {
        var path = Path.Combine(Path.GetTempPath(), $"at-timing-{Guid.NewGuid():N}.img");
        File.WriteAllBytes(path, new byte[4 * 17 * 512]);
        var controller = new Wd1003Controller(timedDrives: true, cpuClockHz: Hz);
        var drive = new HardDrive(controller, "C");
        try
        {
            drive.Attach(RawHardDiskImage.Open(path, writable: false), Path.GetFileName(path));
            controller.Advance(0);
            Select(controller, 1);
            controller.Out(0x1F7, 0x20);
            controller.Advance(0);
            controller.Advance(1000);
            var state = controller.CaptureState();
            controller.Advance(3916);
            Assert.Equal(0x58, controller.In(0x3F6));
            controller.RestoreState(state);
            controller.Advance(3915);
            Assert.Equal(0x90, controller.In(0x3F6));
            controller.Advance(1);
            Assert.Equal(0x58, controller.In(0x3F6));
        }
        finally
        {
            drive.Dispose();
            File.Delete(path);
        }
    }

    private static void Select(Wd1003Controller controller, byte sector, byte cylinder = 0)
    {
        controller.Out(0x1F2, 1); controller.Out(0x1F3, sector);
        controller.Out(0x1F4, cylinder); controller.Out(0x1F5, 0); controller.Out(0x1F6, 0xA0);
    }

    private sealed class CountingDma : IFdcDma
    {
        public int Count { get; private set; }
        public bool Write(byte value, out bool terminalCount) { terminalCount = ++Count == 512; return true; }
        public bool Read(out byte value, out bool terminalCount) { value = 0; terminalCount = false; return false; }
    }

    private sealed class Floppy : IDiskImage
    {
        private readonly byte[] _sector = Enumerable.Repeat((byte)0x5A, 512).ToArray();
        public int Tracks => 80;
        public int Sides => 2;
        public int SectorsPerTrack => 15;
        public int SectorSize => 512;
        public bool IsWritable => true;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => _sector;
        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) => data.CopyTo(_sector);
    }

    private sealed class HardDisk : IHardDiskImage
    {
        public byte[] Data { get; } = new byte[512];
        public int Cylinders => 615;
        public int Heads => 4;
        public int SectorsPerTrack => 17;
        public long TotalSectors => (long)Cylinders * Heads * SectorsPerTrack;
        public bool IsWritable => true;
        public void ReadSector(long lba, Span<byte> destination) { Data.CopyTo(destination); destination[0] = 0; destination[1] = 1; }
        public void WriteSector(long lba, ReadOnlySpan<byte> source) => source.CopyTo(Data);
        public void Dispose() { }
    }
}
