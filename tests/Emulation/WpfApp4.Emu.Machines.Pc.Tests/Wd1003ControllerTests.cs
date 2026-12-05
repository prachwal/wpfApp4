using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Cpu.I80286;


using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class Wd1003ControllerTests
{
    [Fact]
    public void AtBusWordPio_ShouldReadWriteSector_AndReportErrorsAndIrq14()
    {
        var bus = new AtBus();
        var disk = new TestDisk(writable: true);
        var drive = new HardDrive(bus.HardDiskController, "C");
        drive.Attach(disk, "type2.img");
        bus.Advance(1);

        SelectSector(bus, 1);
        bus.Out(0x1F7, 0x20);
        Assert.Equal(0x58, bus.In(0x3F6));
        Assert.True(bus.InterruptController.InterruptPending);
        var first = bus.InWord(0x1F0);
        Assert.Equal(0x0100, first);
        ushort last = 0;
        for (var i = 1; i < 256; i++) last = bus.InWord(0x1F0);
        Assert.Equal(0xAA55, last); // MBR signature.
        Assert.Equal(0x50, bus.In(0x1F7));

        SelectSector(bus, 2); // first MBR partition's FAT boot sector
        bus.Out(0x1F7, 0x20);
        Assert.Equal(0x0100, bus.InWord(0x1F0));
        ushort bootLast = 0;
        for (var i = 1; i < 256; i++) bootLast = bus.InWord(0x1F0);
        Assert.Equal(0xAA55, bootLast);

        SelectSector(bus, 3);
        bus.Out(0x1F7, 0x30);
        for (var i = 0; i < 256; i++) bus.OutWord(0x1F0, (ushort)(0xA500 | i));
        Assert.Equal(0x50, bus.In(0x3F6));

        SelectSector(bus, 3);
        bus.Out(0x1F7, 0x20);
        for (var i = 0; i < 256; i++) Assert.Equal((ushort)(0xA500 | i), bus.InWord(0x1F0));

        bus.Out(0x1F2, 1); bus.Out(0x1F3, 1); bus.Out(0x1F4, 0x67); bus.Out(0x1F5, 0x02); bus.Out(0x1F6, 0xA0);
        bus.Out(0x1F7, 0x20);
        Assert.Equal(0x51, bus.In(0x1F7));
        Assert.Equal(0x10, bus.In(0x1F1));
        Assert.True(bus.InterruptController.InterruptPending);
        drive.Dispose();
    }

    [Fact]
    public void SecondDrive_ShouldBeSelectedByDriveHeadBit4_AndKeepItsOwnData()
    {
        var bus = new AtBus();
        var c = new HardDrive(bus.HardDiskController, "C");
        var d = new HardDrive(bus.HardDiskController, "D", 1);
        c.Attach(new TestDisk(writable: true), "c.img");
        d.Attach(new TestDisk(writable: true), "d.img");
        bus.Advance(1);

        // Zapis do D: (1F6 = B0) nie może zmienić C: (1F6 = A0).
        bus.Out(0x1F2, 1); bus.Out(0x1F3, 3); bus.Out(0x1F4, 0); bus.Out(0x1F5, 0); bus.Out(0x1F6, 0xB0);
        bus.Out(0x1F7, 0x30);
        for (var i = 0; i < 256; i++) bus.OutWord(0x1F0, 0xD0D0);

        bus.Out(0x1F2, 1); bus.Out(0x1F3, 3); bus.Out(0x1F6, 0xB0);
        bus.Out(0x1F7, 0x20);
        Assert.Equal(0xD0D0, bus.InWord(0x1F0));
        for (var i = 1; i < 256; i++) bus.InWord(0x1F0);

        bus.Out(0x1F2, 1); bus.Out(0x1F3, 3); bus.Out(0x1F6, 0xA0);
        bus.Out(0x1F7, 0x20);
        Assert.NotEqual(0xD0D0, bus.InWord(0x1F0));
        c.Dispose(); d.Dispose();
    }

    [Fact]
    public void ActivityLed_ShouldLightOnlyTheDriveBeingAccessed()
    {
        var bus = new AtBus();
        var c = new HardDrive(bus.HardDiskController, "C");
        var d = new HardDrive(bus.HardDiskController, "D", 1);
        c.Attach(new TestDisk(writable: true), "c.img");
        d.Attach(new TestDisk(writable: true), "d.img");
        bus.Advance(1);

        bus.Out(0x1F2, 1); bus.Out(0x1F3, 1); bus.Out(0x1F4, 0); bus.Out(0x1F5, 0); bus.Out(0x1F6, 0xB0); // odczyt z D:
        bus.Out(0x1F7, 0x20);

        Assert.Equal(DriveActivity.Read, d.Activity);
        Assert.Equal(DriveActivity.Idle, c.Activity);
        c.Dispose(); d.Dispose();
    }

    [Fact]
    public void MultiSectorRead_ShouldReportBusyBetweenSectors_ThenDrqAndIrq14()
    {
        // BIOS AT po REP INSW czyta status: BSY = będą kolejne sektory (pętla do WAIT na IRQ14), brak BSY = koniec.
        var controller = new Wd1003Controller(() => _irqs++);
        var drive = new HardDrive(controller, "C");
        var disk = new TestDisk(writable: false);
        drive.Attach(disk, "type2.img");
        controller.Advance(1);
        controller.Out(0x1F2, 2); controller.Out(0x1F3, 1); controller.Out(0x1F4, 0); controller.Out(0x1F5, 0); controller.Out(0x1F6, 0xA0);
        controller.Out(0x1F7, 0x20);
        Assert.Equal(0x58, controller.In(0x1F7));
        for (var i = 0; i < 256; i++)
        {
            var expected = (ushort)(disk.GetByte(i * 2) | (disk.GetByte(i * 2 + 1) << 8));
            Assert.Equal(expected, controller.InWord(0x1F0));
        }
        var irqsAfterFirst = _irqs;

        Assert.Equal(0x80, controller.In(0x1F7) & 0x88);
        controller.Advance(10_000);
        controller.Advance(2_000);
        Assert.Equal(0x58, controller.In(0x1F7));
        Assert.Equal(irqsAfterFirst + 1, _irqs);
        for (var i = 0; i < 256; i++)
        {
            var offset = 512 + i * 2;
            var expected = (ushort)(disk.GetByte(offset) | (disk.GetByte(offset + 1) << 8));
            Assert.Equal(expected, controller.InWord(0x1F0));
        }
        drive.Dispose();
    }

    private int _irqs;

    [Fact]
    public void Identify_ShouldReturnType2Geometry()
    {
        var controller = new Wd1003Controller();
        var drive = new HardDrive(controller, "C");
        drive.Attach(new TestDisk(writable: false), "type2.img");
        controller.Advance(1);
        controller.Out(0x1F7, 0xEC);
        Assert.Equal(0x58, controller.In(0x1F7));
        Assert.Equal(0, controller.InWord(0x1F0));
        Assert.Equal(615, controller.InWord(0x1F0));
        controller.InWord(0x1F0);
        Assert.Equal(4, controller.InWord(0x1F0));
        controller.InWord(0x1F0);
        Assert.Equal(512, controller.InWord(0x1F0));
        Assert.Equal(17, controller.InWord(0x1F0));
        drive.Dispose();
    }

    [Fact]
    public void EmptySlave_ShouldNotEchoProbeWrites()
    {
        var controller = new Wd1003Controller();
        var drive = new HardDrive(controller, "C");
        drive.Attach(new TestDisk(writable: false), "c.img");
        controller.Advance(1);
        controller.Out(0x1F6, 0xB0); // select slave, none attached
        controller.Out(0x1F2, 0x55);
        controller.Out(0x1F3, 0xAA);
        Assert.Equal(0, controller.In(0x1F2));
        Assert.Equal(0, controller.In(0x1F3));
        controller.Out(0x1F6, 0xA0); // master still works
        controller.Out(0x1F2, 0x55);
        Assert.Equal(0x55, controller.In(0x1F2));
        drive.Dispose();
    }

    [Fact]
    public void SetParameters_ShouldAcceptType2Geometry()
    {
        var controller = new Wd1003Controller();
        var drive = new HardDrive(controller, "C");
        drive.Attach(new TestDisk(writable: true), "type2.img");
        controller.Advance(1);
        controller.Out(0x1F2, 17);
        controller.Out(0x1F6, 0xA3);
        controller.Out(0x1F7, 0x91);
        Assert.Equal(0x50, controller.In(0x1F7));
        drive.Dispose();
    }

    [Fact]
    public void Diagnostic_ShouldReportPassedCodeWhenDiskIsPresent()
    {
        var controller = new Wd1003Controller();
        var drive = new HardDrive(controller, "C");
        drive.Attach(new TestDisk(writable: false), "type2.img");
        controller.Advance(1);

        controller.Out(0x1F7, 0x90);

        Assert.Equal(0x50, controller.In(0x1F7));
        Assert.Equal(0x01, controller.In(0x1F1));
        drive.Dispose();
    }

    [Fact]
    public void Recalibrate_ShouldReportDriveReadyAndSeekComplete()
    {
        var controller = new Wd1003Controller();
        var drive = new HardDrive(controller, "C");
        drive.Attach(new TestDisk(writable: false), "type2.img");
        controller.Advance(1);

        controller.Out(0x1F7, 0x10);

        Assert.Equal(0x50, controller.In(0x1F7));
        drive.Dispose();
    }

    [Fact]
    public void Reset_ShouldReportDriveReadyAndSeekCompleteWhenDiskIsPresent()
    {
        var controller = new Wd1003Controller();
        var drive = new HardDrive(controller, "C");
        drive.Attach(new TestDisk(writable: false), "type2.img");
        controller.Advance(1);

        controller.Reset();

        Assert.Equal(0x50, controller.In(0x1F7));
        drive.Dispose();
    }

    [Fact]
    public void ReadVerifySectors_ShouldValidateAddressWithoutTransfer()
    {
        var bus = new AtBus();
        var drive = new HardDrive(bus.HardDiskController, "C");
        drive.Attach(new TestDisk(writable: false), "type2.img");
        bus.Advance(1);

        SelectSector(bus, 1);
        bus.Out(0x1F7, 0x40);
        Assert.Equal(0x50, bus.In(0x1F7));
        Assert.Equal(0x00, bus.In(0x1F1));
        Assert.True(bus.InterruptController.InterruptPending);

        bus.Out(0x1F2, 1); bus.Out(0x1F3, 1); bus.Out(0x1F4, 0x67); bus.Out(0x1F5, 0x02); bus.Out(0x1F6, 0xA0);
        bus.Out(0x1F7, 0x40);
        Assert.Equal(0x51, bus.In(0x1F7));
        Assert.Equal(0x10, bus.In(0x1F1));
        drive.Dispose();
    }

    [Fact]
    public void NoRetryVariants_ShouldBehaveLikeBaseCommands()
    {
        var bus = new AtBus();
        var drive = new HardDrive(bus.HardDiskController, "C");
        drive.Attach(new TestDisk(writable: true), "type2.img");
        bus.Advance(1);

        SelectSector(bus, 1);
        bus.Out(0x1F7, 0x21);
        Assert.Equal(0x58, bus.In(0x1F7));
        Assert.Equal(0x0100, bus.InWord(0x1F0));

        SelectSector(bus, 1);
        bus.Out(0x1F7, 0x41);
        Assert.Equal(0x50, bus.In(0x1F7));

        SelectSector(bus, 3);
        bus.Out(0x1F7, 0x31);
        Assert.Equal(0x58, bus.In(0x1F7));

        bus.Out(0x1F7, 0x13);
        Assert.Equal(0x50, bus.In(0x1F7));
        bus.Out(0x1F7, 0x75);
        Assert.Equal(0x50, bus.In(0x1F7));
        drive.Dispose();
    }

    [Fact]
    public void CpuRepInsw_ShouldTransferAtaDataWordThroughAtBus()
    {
        var bus = new AtBus();
        var drive = new HardDrive(bus.HardDiskController, "C");
        var disk = new TestDisk(writable: false);
        drive.Attach(disk, "type2.img");
        bus.Advance(1);
        SelectSector(bus, 1);
        bus.Out(0x1F7, 0x20);

        // Read a complete 512-byte sector through the 286 REP INSW path, not just one word.
        byte[] program = [0xBA, 0xF0, 0x01, 0xB9, 0x00, 0x01, 0xBF, 0x00, 0x01, 0xF3, 0x6D];
        for (var i = 0; i < program.Length; i++) bus.Write((uint)i, program[i]);
        var cpu = new Cpu80286(bus, bus);
        cpu.SetRegister("CS", 0); cpu.SetRegister("IP", 0); cpu.SetRegister("ES", 0);
        cpu.Step(); cpu.Step(); cpu.Step();
        for (var i = 0; i < 8 && cpu.CX != 0; i++) cpu.Step();

        for (var i = 0; i < 512; i++)
        {
            Assert.True(disk.GetByte(i) == bus.Read((uint)(0x100 + i)), $"offset {i:X3}");
        }
        Assert.Equal(0, cpu.CX);
        Assert.Equal(0x0300, cpu.GetRegister("DI"));
        drive.Dispose();
    }

    [Fact]
    public void CpuRepInsw_ShouldReadHighSectorOnSecondHeadWithoutDataCorruption()
    {
        var bus = new AtBus();
        var drive = new HardDrive(bus.HardDiskController, "C");
        var disk = new PatternDisk();
        drive.Attach(disk, "pattern.img");
        bus.Advance(1);
        SelectChs(bus, cylinder: 0, head: 1, sector: 16); // LBA 32: standard FAT root directory sector.
        bus.Out(0x1F7, 0x20);

        byte[] program = [0xBA, 0xF0, 0x01, 0xB9, 0x00, 0x01, 0xBF, 0x00, 0x01, 0xF3, 0x6D];
        for (var i = 0; i < program.Length; i++) bus.Write((uint)i, program[i]);
        var cpu = new Cpu80286(bus, bus);
        cpu.SetRegister("CS", 0); cpu.SetRegister("IP", 0); cpu.SetRegister("ES", 0);
        cpu.Step(); cpu.Step(); cpu.Step();
        for (var i = 0; i < 8 && cpu.CX != 0; i++) cpu.Step();

        for (var i = 0; i < 512; i++)
            Assert.True(disk.GetByte(32, i) == bus.Read((uint)(0x100 + i)), $"LBA 32 offset {i:X3}");
        Assert.Equal(0, cpu.CX);
        drive.Dispose();
    }

    [Theory]
    [InlineData("freedos-hdd-10mb.img", 17, 0, 1, 1)]
    [InlineData("freedos-games-hdd-32mb.img", 17, 0, 1, 1)]
    [InlineData("freedos-games-hdd-32mb.img", 32, 0, 1, 16)]
    public void CpuRepInsw_ShouldMatchActualImageSector(string imageName, long lba, byte cylinder, byte head, byte sector)
    {
        var images = Environment.GetEnvironmentVariable("WPFAPP_TEST_IMAGES");
        if (string.IsNullOrWhiteSpace(images)) return;
        var imagePath = Path.Combine(images, "ibm-pc-5150", imageName);
        if (!File.Exists(imagePath)) return;
        var expected = File.ReadAllBytes(imagePath).AsSpan(checked((int)(lba * 512)), 512).ToArray();
        var bus = new AtBus();
        var drive = new HardDrive(bus.HardDiskController, "C");
        drive.Attach(RawHardDiskImage.Open(imagePath, writable: false), "games.img");
        bus.Advance(1);
        Wd1003SectorAccess? access = null;
        bus.HardDiskController.SectorRead += item => access = item;
        SelectChs(bus, cylinder, head, sector);
        bus.Out(0x1F7, 0x20);

        byte[] program = [0xBA, 0xF0, 0x01, 0xB9, 0x00, 0x01, 0xBF, 0x00, 0x01, 0xF3, 0x6D];
        for (var i = 0; i < program.Length; i++) bus.Write((uint)i, program[i]);
        var cpu = new Cpu80286(bus, bus);
        cpu.SetRegister("CS", 0); cpu.SetRegister("IP", 0); cpu.SetRegister("ES", 0);
        cpu.Step(); cpu.Step(); cpu.Step();
        for (var i = 0; i < 8 && cpu.CX != 0; i++) cpu.Step();

        for (var i = 0; i < 512; i++)
            Assert.True(expected[i] == bus.Read((uint)(0x100 + i)), $"LBA {lba}, offset {i:X3}");
        Assert.Equal(lba, access?.Lba);
        Assert.Equal(0, cpu.CX);
        drive.Dispose();
    }

    [Fact]
    public void CpuRepOutsw_ShouldTransmitEveryWordOfSectorInOrder()
    {
        var bus = new AtBus();
        var drive = new HardDrive(bus.HardDiskController, "C");
        var disk = new TestDisk(writable: true);
        drive.Attach(disk, "write-test.img");
        bus.Advance(1);
        SelectSector(bus, 3); // LBA 2, outside the MBR/VBR fixture sectors.
        bus.Out(0x1F7, 0x30);

        for (var i = 0; i < 512; i++) bus.Write((uint)(0x100 + i), (byte)(i * 13 + 7));
        byte[] program = [0xBA, 0xF0, 0x01, 0xB9, 0x00, 0x01, 0xBE, 0x00, 0x01, 0xF3, 0x6F];
        for (var i = 0; i < program.Length; i++) bus.Write((uint)i, program[i]);
        var cpu = new Cpu80286(bus, bus);
        cpu.SetRegister("CS", 0); cpu.SetRegister("IP", 0); cpu.SetRegister("DS", 0);
        cpu.Step(); cpu.Step(); cpu.Step();
        for (var i = 0; i < 8 && cpu.CX != 0; i++) cpu.Step();

        Assert.Equal(0, cpu.CX);
        Assert.Equal(0x0300, cpu.GetRegister("SI"));
        for (var i = 0; i < 512; i++) Assert.Equal((byte)(i * 13 + 7), disk.GetByte(1024 + i));
        Assert.Equal(0x50, bus.In(0x3F6));
        drive.Dispose();
    }

    [Fact]
    public void BytePio_ShouldPreserveBothLanesForReadAndWrite()
    {
        var bus = new AtBus();
        var drive = new HardDrive(bus.HardDiskController, "C");
        var disk = new TestDisk(writable: true);
        drive.Attach(disk, "byte-test.img");
        bus.Advance(1);

        SelectSector(bus, 1);
        bus.Out(0x1F7, 0x20);
        for (var i = 0; i < 512; i += 2)
        {
            Assert.Equal(disk.GetByte(i), bus.In(0x1F0));
            Assert.Equal(disk.GetByte(i + 1), bus.In(0x1F1));
        }

        SelectSector(bus, 3);
        bus.Out(0x1F7, 0x30);
        for (var i = 0; i < 512; i += 2)
        {
            var low = (byte)(i * 13 + 7);
            var high = (byte)((i + 1) * 13 + 7);
            bus.Out(0x1F0, low);
            bus.Out(0x1F1, high);
        }
        for (var i = 0; i < 512; i++) Assert.Equal((byte)(i * 13 + 7), disk.GetByte(1024 + i));
        drive.Dispose();
    }

    private static void SelectSector(AtBus bus, byte sector)
    {
        bus.Out(0x1F2, 1); bus.Out(0x1F3, sector); bus.Out(0x1F4, 0); bus.Out(0x1F5, 0); bus.Out(0x1F6, 0xA0);
    }

    private static void SelectChs(AtBus bus, byte cylinder, byte head, byte sector)
    {
        bus.Out(0x1F2, 1); bus.Out(0x1F3, sector); bus.Out(0x1F4, cylinder); bus.Out(0x1F5, 0);
        bus.Out(0x1F6, (byte)(0xA0 | head));
    }

    private sealed class PatternDisk : IHardDiskImage
    {
        private readonly byte[] _data = new byte[64 * 512];
        public PatternDisk()
        {
            for (var lba = 0; lba < 64; lba++)
            for (var offset = 0; offset < 512; offset++)
                _data[lba * 512 + offset] = (byte)(lba * 29 + offset * 7);
        }
        public int Cylinders => 1024;
        public int Heads => 4;
        public int SectorsPerTrack => 17;
        public long TotalSectors => (long)Cylinders * Heads * SectorsPerTrack;
        public bool IsWritable => false;
        public byte GetByte(int lba, int offset) => _data[lba * 512 + offset];
        public void ReadSector(long lba, Span<byte> destination) => _data.AsSpan(checked((int)(lba * 512)), 512).CopyTo(destination);
        public void WriteSector(long lba, ReadOnlySpan<byte> source) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class TestDisk : IHardDiskImage
    {
        private readonly bool _writable;
        private readonly byte[] _data = new byte[3 * 512];
        public TestDisk(bool writable)
        {
            _writable = writable;
            for (var i = 0; i < _data.Length; i++) _data[i] = (byte)i;
            _data[0x1BE + 4] = 0x06; // FAT16 partition entry.
            BitConverter.TryWriteBytes(_data.AsSpan(0x1BE + 8, 4), 1u);
            BitConverter.TryWriteBytes(_data.AsSpan(0x1BE + 12, 4), 2u);
            _data[510] = 0x55; _data[511] = 0xAA;
            _data[512 + 510] = 0x55; _data[512 + 511] = 0xAA;
        }
        public int Cylinders => 615;
        public int Heads => 4;
        public int SectorsPerTrack => 17;
        public long TotalSectors => (long)Cylinders * Heads * SectorsPerTrack;
        public bool IsWritable => _writable;
        public byte GetByte(int offset) => _data[offset];

        public void ReadSector(long lba, Span<byte> destination) => _data.AsSpan(checked((int)(lba * 512)), 512).CopyTo(destination);
        public void WriteSector(long lba, ReadOnlySpan<byte> source) => source.CopyTo(_data.AsSpan(checked((int)(lba * 512)), 512));
        public void Dispose() { }
    }

    [Fact]
    public void HardDriveEject_ClosesTheImageFile_EvenWhenTheMachineIsNotRunning()
    {
        var bus = new AtBus();
        var path = Path.Combine(Path.GetTempPath(), $"wd-eject-{Guid.NewGuid():N}.img");
        File.WriteAllBytes(path, new byte[16 * 63 * 512]); // jeden cylinder
        try
        {
            var drive = new HardDrive(bus.HardDiskController, "C");
            drive.Insert(path, writable: true);
            bus.Advance(1); // obraz podpięty do kontrolera
            drive.Eject(); // bez kolejnego kroku maszyny

            // Plik nie może być już otwarty przez kontroler: wyłączny zapis musi się udać.
            using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(exclusive.CanWrite);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void HardDriveEject_BeforeAdvance_ClosesTheQueuedImage()
    {
        var bus = new AtBus();
        var path = Path.Combine(Path.GetTempPath(), $"wd-eject-q-{Guid.NewGuid():N}.img");
        File.WriteAllBytes(path, new byte[16 * 63 * 512]);
        try
        {
            var drive = new HardDrive(bus.HardDiskController, "C");
            drive.Insert(path, writable: true); // jeszcze w kolejce, bez Advance
            drive.Eject();

            using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(exclusive.CanWrite);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
