using Xunit;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaGayleIdeTests
{
    [Fact]
    public void GayleIdReturnsD0MsbFirstAndResetsOnWrite()
    {
        AmigaGayleIde ide = new();
        ide.WriteGayleId();
        byte id = 0;
        for (int i = 0; i < 8; i++)
            id = (byte)((id << 1) | ((ide.ReadGayleId() >> 7) & 1));
        Assert.Equal(0xD0, id);
    }

    [Fact]
    public void IdentifyReadWriteAndSnapshotWorkOverIdeRegisters()
    {
        AmigaGayleIde ide = new();
        byte[] hdf = new byte[AmigaHardDisk.SectorBytes * 64]; // 2 cyl x 1 head x 32 spt
        ide.Disk.AttachImage(hdf);
        bool irqFired = false;
        ide.IrqChanged = active => irqFired |= active;
        ide.WriteByte(AmigaGayleIde.IdeStart + 0xA000, 0x80); // enable IDE IRQ

        // IDENTIFY DEVICE (Amiga scsi.device byte-swaps numeric words from Gayle's 16-bit data port)
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x001A, 0xA0); // master
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x001E, 0xEC);
        Assert.True(irqFired);
        Assert.Equal(0x4000, ide.ReadDataWord()); // word 0: 0x0040 byte-swapped
        Assert.Equal(0x0200, ide.ReadDataWord()); // word 1: 2 cylinders byte-swapped
        for (int i = 2; i < 256; i++) ide.ReadDataWord();

        // WRITE SECTORS (LBA 5)
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x000A, 1);
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x000E, 5);
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x0012, 0);
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x0016, 0);
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x001A, 0xE0); // LBA mode, master
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x001E, 0x30);
        for (int w = 0; w < 256; w++)
            ide.WriteDataWord((ushort)(0x5A00 + w));
        Assert.True(ide.Disk.IsDirty);

        // READ SECTORS (LBA 5)
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x001E, 0x20);
        Assert.Equal(0x5A00, ide.ReadDataWord());
        AmigaGayleIdeSnapshot snap = ide.Capture();
        ide.Reset();
        ide.Restore(snap);
        Assert.Equal(0x5A01, ide.ReadDataWord());
    }

    [Fact]
    public void LongReadAndWriteOverGayleIdeDataPortUseBothWords()
    {
        byte[] rom = new byte[512 * 1024];
        AmigaProfile profile = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m-hdd");
        AmigaMachine machine = AmigaMachine.Create(profile, rom);
        AmigaBus bus = machine.Bus;
        byte[] hdf = new byte[AmigaHardDisk.SectorBytes * 64];
        bus.GayleIde!.Disk.AttachImage(hdf);

        // WRITE SECTORS (LBA 1) using 32-bit long writes at $DA0000
        var fc = WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData;
        bus.WriteByte(AmigaGayleIde.IdeStart + 0x000A, 1, fc);
        bus.WriteByte(AmigaGayleIde.IdeStart + 0x000E, 1, fc);
        bus.WriteByte(AmigaGayleIde.IdeStart + 0x0012, 0, fc);
        bus.WriteByte(AmigaGayleIde.IdeStart + 0x0016, 0, fc);
        bus.WriteByte(AmigaGayleIde.IdeStart + 0x001A, 0xE0, fc);
        bus.WriteByte(AmigaGayleIde.IdeStart + 0x001E, 0x30, fc);
        for (int i = 0; i < 128; i++)
            bus.WriteLongBigEndian(AmigaGayleIde.IdeStart, (uint)(0x12340000 + i), fc);

        // READ SECTORS (LBA 1) using 32-bit long reads at $DA0000
        bus.WriteByte(AmigaGayleIde.IdeStart + 0x001E, 0x20, fc);
        Assert.Equal(0x12340000u, bus.ReadLongBigEndian(AmigaGayleIde.IdeStart, fc));
        Assert.Equal(0x12340001u, bus.ReadLongBigEndian(AmigaGayleIde.IdeStart, fc));
    }

    [Fact]
    public void TaskfileRegistersDecodeOnFourByteBoundaries()
    {
        AmigaGayleIde ide = new();
        byte[] hdf = new byte[AmigaHardDisk.SectorBytes * 64];
        ide.Disk.AttachImage(hdf);

        // Kickstart scsi.device accesses Gayle taskfile at 4-byte-aligned addresses ($DA2004..$DA201C, $DA3018).
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x2008, 0x03);
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x200C, 0x07);
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x2010, 0x34);
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x2014, 0x12);
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x2018, 0xE0);
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x3018, 0x00);

        Assert.Equal(0x03, ide.ReadByte(AmigaGayleIde.IdeStart + 0x2008));
        Assert.Equal(0x07, ide.ReadByte(AmigaGayleIde.IdeStart + 0x200C));
        Assert.Equal(0x34, ide.ReadByte(AmigaGayleIde.IdeStart + 0x2010));
        Assert.Equal(0x12, ide.ReadByte(AmigaGayleIde.IdeStart + 0x2014));
        Assert.Equal(0xE0, ide.ReadByte(AmigaGayleIde.IdeStart + 0x2018));
        Assert.Equal(0x50, ide.ReadByte(AmigaGayleIde.IdeStart + 0x201C));
        Assert.Equal(0x50, ide.ReadByte(AmigaGayleIde.IdeStart + 0x3018));

        // Alternate offsets (+2) in the same 4-byte slot resolve to the same registers.
        Assert.Equal(0x34, ide.ReadByte(AmigaGayleIde.IdeStart + 0x2012));
        Assert.Equal(0xE0, ide.ReadByte(AmigaGayleIde.IdeStart + 0x201A));
    }
}
