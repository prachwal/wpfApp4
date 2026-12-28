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
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x9000, 0x80); // enable IDE IRQ

        // IDENTIFY DEVICE
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x001A, 0xA0); // master
        ide.WriteByte(AmigaGayleIde.IdeStart + 0x001E, 0xEC);
        Assert.True(irqFired);
        Assert.Equal(0x0040, ide.ReadDataWord()); // word 0: fixed disk
        Assert.Equal(2, ide.ReadDataWord());      // word 1: cylinders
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
}
