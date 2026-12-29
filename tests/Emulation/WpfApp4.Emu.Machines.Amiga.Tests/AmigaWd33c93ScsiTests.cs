using System.Buffers.Binary;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaWd33c93ScsiTests
{
    private static void WriteReg(AmigaWd33c93Scsi scsi, byte reg, byte value)
    {
        scsi.WriteByte(AmigaWd33c93Scsi.StartAddress + 0x41, reg);
        scsi.WriteByte(AmigaWd33c93Scsi.StartAddress + 0x43, value);
    }

    private static byte ReadReg(AmigaWd33c93Scsi scsi, byte reg)
    {
        scsi.WriteByte(AmigaWd33c93Scsi.StartAddress + 0x41, reg);
        return scsi.ReadByte(AmigaWd33c93Scsi.StartAddress + 0x43);
    }

    [Fact]
    public void ResetWithEafReportsWd33c93aStatus01AndRaisesIrq()
    {
        var scsi = new AmigaWd33c93Scsi();
        scsi.WriteWordBigEndian(AmigaWd33c93Scsi.StartAddress + 0x0A, 0x04); // INTEN
        WriteReg(scsi, 0x00, 0x0F); // OWN_ID = 7, EAF = 1
        WriteReg(scsi, 0x18, 0x00); // RESET command

        Assert.True(scsi.IrqAsserted);
        Assert.Equal(0x01, ReadReg(scsi, 0x17)); // clears AUX_INT
        Assert.False(scsi.IrqAsserted);
    }

    [Fact]
    public void SelectionTimeoutForNonZeroIdOrMissingDisk()
    {
        var scsi = new AmigaWd33c93Scsi();
        WriteReg(scsi, 0x15, 0x00); // Target ID 0, no disk attached
        WriteReg(scsi, 0x18, 0x08); // SELECT_WITH_ATN_AND_XFER
        Assert.Equal(0x42, ReadReg(scsi, 0x17));

        scsi.Disk.AttachImage(new byte[512 * 64]);
        WriteReg(scsi, 0x15, 0x02); // Target ID 2
        WriteReg(scsi, 0x18, 0x08);
        Assert.Equal(0x42, ReadReg(scsi, 0x17));
    }

    [Fact]
    public void InquiryReadCapacityAndDmaWriteReadRoundTrip()
    {
        var ram = new byte[4096];
        var scsi = new AmigaWd33c93Scsi();
        scsi.AttachDmaBus(addr => ram[addr], (addr, val) => ram[addr] = val);
        scsi.Disk.AttachImage(new byte[512 * 64]); // 64 sectors

        // INQUIRY on LUN 0 via DMA -> $0100
        scsi.WriteLongBigEndian(AmigaWd33c93Scsi.StartAddress + 0x0C, 0x0100);
        scsi.WriteWordBigEndian(AmigaWd33c93Scsi.StartAddress + 0x0A, 0x04); // DDIR=0 (read), INTEN=1
        scsi.WriteWordBigEndian(AmigaWd33c93Scsi.StartAddress + 0x12, 0x00); // ST_DMA
        WriteReg(scsi, 0x01, 0x80); // DMA mode
        WriteReg(scsi, 0x03, 0x12); // INQUIRY
        WriteReg(scsi, 0x07, 36);   // alloc len
        WriteReg(scsi, 0x0F, 0x00); // LUN 0
        WriteReg(scsi, 0x12, 0x00); WriteReg(scsi, 0x13, 0x00); WriteReg(scsi, 0x14, 36);
        WriteReg(scsi, 0x15, 0x00); // Target 0
        WriteReg(scsi, 0x18, 0x08); // SELECT_WITH_ATN_AND_XFER

        Assert.Equal(0x16, ReadReg(scsi, 0x17));
        Assert.Equal(0x00, ram[0x0100]); // Direct-access HDD
        Assert.Equal((byte)'W', ram[0x0108]);

        // INQUIRY on LUN 1 must return 0x7F (not present)
        scsi.WriteLongBigEndian(AmigaWd33c93Scsi.StartAddress + 0x0C, 0x0200);
        WriteReg(scsi, 0x0F, 0x01); // LUN 1
        WriteReg(scsi, 0x18, 0x08);
        Assert.Equal(0x7F, ram[0x0200]);

        // READ CAPACITY(10)
        scsi.WriteLongBigEndian(AmigaWd33c93Scsi.StartAddress + 0x0C, 0x0300);
        WriteReg(scsi, 0x03, 0x25);
        WriteReg(scsi, 0x0F, 0x00);
        WriteReg(scsi, 0x12, 0x00); WriteReg(scsi, 0x13, 0x00); WriteReg(scsi, 0x14, 8);
        WriteReg(scsi, 0x18, 0x08);
        Assert.Equal(63u, BinaryPrimitives.ReadUInt32BigEndian(ram.AsSpan(0x0300, 4)));
        Assert.Equal(512u, BinaryPrimitives.ReadUInt32BigEndian(ram.AsSpan(0x0304, 4)));

        // WRITE(10) sector 5 from $0400 then READ(10) back to $0800
        BinaryPrimitives.WriteUInt32BigEndian(ram.AsSpan(0x0400, 4), 0xDEAD_BEEFu);
        scsi.WriteLongBigEndian(AmigaWd33c93Scsi.StartAddress + 0x0C, 0x0400);
        scsi.WriteWordBigEndian(AmigaWd33c93Scsi.StartAddress + 0x0A, 0x06); // DDIR=1 (write), INTEN=1
        WriteReg(scsi, 0x03, 0x2A); // WRITE(10)
        WriteReg(scsi, 0x05, 0); WriteReg(scsi, 0x06, 0); WriteReg(scsi, 0x07, 0); WriteReg(scsi, 0x08, 5); // LBA 5
        WriteReg(scsi, 0x0A, 0); WriteReg(scsi, 0x0B, 1); // count 1
        WriteReg(scsi, 0x18, 0x08);
        Assert.True(scsi.Disk.IsDirty);

        scsi.WriteLongBigEndian(AmigaWd33c93Scsi.StartAddress + 0x0C, 0x0800);
        scsi.WriteWordBigEndian(AmigaWd33c93Scsi.StartAddress + 0x0A, 0x04); // DDIR=0 (read), INTEN=1
        WriteReg(scsi, 0x03, 0x28); // READ(10)
        WriteReg(scsi, 0x18, 0x08);
        Assert.Equal(0xDEAD_BEEFu, BinaryPrimitives.ReadUInt32BigEndian(ram.AsSpan(0x0800, 4)));
    }
}
