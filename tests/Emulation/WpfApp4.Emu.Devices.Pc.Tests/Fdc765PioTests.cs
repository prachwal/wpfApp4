using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class Fdc765PioTests
{
    private static byte[] CreateDsk(
        int tracks = 2,
        int heads = 1,
        byte sectorCount = 2,
        byte firstSectorId = 0xC1,
        byte sizeCode = 2,
        byte status1 = 0,
        byte status2 = 0,
        byte fill = 0xE5)
    {
        var sectorSize = 128 << sizeCode;
        var trackSize = (ushort)(0x100 + sectorCount * sectorSize);
        var data = new byte[0x100 + tracks * heads * trackSize];
        Encoding.ASCII.GetBytes("MV - CPCEMU Disk-File\r\nDisk-Info\r\n").CopyTo(data, 0);
        data[0x30] = (byte)tracks;
        data[0x31] = (byte)heads;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x32, 2), trackSize);

        var offset = 0x100;
        for (var c = 0; c < tracks; c++)
        {
            for (var h = 0; h < heads; h++)
            {
                Encoding.ASCII.GetBytes("Track-Info\r\n").CopyTo(data, offset);
                data[offset + 0x10] = (byte)c;
                data[offset + 0x11] = (byte)h;
                data[offset + 0x14] = sizeCode;
                data[offset + 0x15] = sectorCount;
                data[offset + 0x16] = 0x4E;
                data[offset + 0x17] = fill;
                var dataOffset = offset + 0x100;
                for (var s = 0; s < sectorCount; s++)
                {
                    var entry = offset + 0x18 + s * 8;
                    data[entry] = (byte)c;
                    data[entry + 1] = (byte)h;
                    data[entry + 2] = (byte)(firstSectorId + s);
                    data[entry + 3] = sizeCode;
                    data[entry + 4] = status1;
                    data[entry + 5] = status2;
                    Array.Fill(data, (byte)(fill + s), dataOffset, sectorSize);
                    dataOffset += sectorSize;
                }
                offset += trackSize;
            }
        }
        return data;
    }

    private static void Command(Fdc765 fdc, params byte[] bytes)
    {
        foreach (var b in bytes) fdc.WriteData(b);
    }

    private static byte[] Result(Fdc765 fdc, int count) =>
        Enumerable.Range(0, count).Select(_ => fdc.ReadData()).ToArray();

    private static byte[] ReadTransfer(Fdc765 fdc, int count)
    {
        fdc.Advance(38 * Fdc765.CyclesPerByte);
        var data = new byte[count];
        for (var i = 0; i < count; i++)
        {
            data[i] = fdc.ReadData();
            if (i + 1 < count) fdc.Advance(Fdc765.CyclesPerByte);
        }
        return data;
    }

    [Fact]
    public void PioMode_MsrPhases_ReadSector_AndEndOfCylinder_ShouldMatchUpd765()
    {
        var fdc = new Fdc765(driveCount: 2, cpuClockHz: 4_000_000, transferMode: FdcTransferMode.Pio);
        Assert.Equal(FdcTransferMode.Pio, fdc.TransferMode);
        Assert.Equal(0x80, fdc.ReadStatus());

        var dsk = DskImage.Load(CreateDsk(), writable: false);
        fdc.QueueDisk(0, dsk);
        fdc.Advance(1);
        Assert.Same(dsk, fdc.Disk(0));

        fdc.SetMotor(true);
        Assert.True(fdc.MotorOn);

        // Read Data: C=0, H=0, R=C1, N=2, EOT=C1 -> single sector then EN (0x40, 0x80)
        fdc.WriteData(0x46);
        Assert.Equal(0x90, fdc.ReadStatus()); // Command phase
        Command(fdc, 0x00, 0, 0, 0xC1, 2, 0xC1, 0x2A, 0xFF);
        Assert.Equal(0x70, fdc.ReadStatus()); // Execution, waiting for data

        var bytes = ReadTransfer(fdc, 512);
        Assert.All(bytes, b => Assert.Equal(0xE5, b));
        Assert.Equal(0xD0, fdc.ReadStatus()); // Result phase

        var st = Result(fdc, 7);
        Assert.Equal(0x40, st[0]); // IC=01 (EN)
        Assert.Equal(0x80, st[1]); // EN
        Assert.Equal(0x00, st[2]);
        Assert.Equal(1, st[3]);    // C+1
        Assert.Equal(1, st[5]);    // R=1
        Assert.Equal(0x80, fdc.ReadStatus()); // Idle
    }

    [Fact]
    public void PioMode_WriteAndFormat_ShouldUpdateDskAndInvokeChanged()
    {
        var fdc = new Fdc765(driveCount: 1, cpuClockHz: 4_000_000, transferMode: FdcTransferMode.Pio);
        var dsk = DskImage.Load(CreateDsk(sectorCount: 1), writable: true);
        var changedCount = 0;
        dsk.Changed = () => changedCount++;
        fdc.InsertDisk(0, dsk);
        fdc.SetMotor(true);

        // Write Data: unit 2 aliases to unit 0 (US1 unconnected)
        Command(fdc, 0x45, 0x02, 0, 0, 0xC1, 2, 0xC1, 0x2A, 0xFF);
        Assert.Equal(0x30, fdc.ReadStatus()); // Execution, waiting for data
        fdc.Advance(22 * Fdc765.CyclesPerByte);
        for (var i = 0; i < 512; i++)
        {
            fdc.WriteData((byte)(i & 0xFF));
            if (i + 1 < 512) fdc.Advance(Fdc765.CyclesPerByte);
        }

        var st = Result(fdc, 7);
        Assert.Equal(0x42, st[0]); // unit 2 | IC=01
        Assert.Equal(0x80, st[1]); // EN
        Assert.Equal(1, changedCount);
        Assert.Equal(DriveActivity.Write, fdc.GetActivity(0));

        // Format Track: SC=1, D=0x5A
        Command(fdc, 0x4D, 0x00, 2, 1, 0x4E, 0x5A);
        Assert.Equal(0xB0, fdc.ReadStatus());
        Command(fdc, 0);
        fdc.Advance(Fdc765.CyclesPerByte);
        Command(fdc, 0);
        fdc.Advance(Fdc765.CyclesPerByte);
        Command(fdc, 0x01);
        fdc.Advance(Fdc765.CyclesPerByte);
        Command(fdc, 2);
        var fmt = Result(fdc, 7);
        Assert.Equal(0x00, fmt[0]);
        Assert.Equal(2, changedCount);
        Assert.All(dsk.Track(0, 0)!.Sectors[0].Data, b => Assert.Equal(0x5A, b));
    }

    [Fact]
    public void PioMode_RecalibrateUnconnectedDrive_ReadId_AndOverrun()
    {
        var fdc = new Fdc765(driveCount: 1, cpuClockHz: 4_000_000, transferMode: FdcTransferMode.Pio);

        // Recalibrate unconnected unit 1 -> ST0 0x71 (EC)
        Command(fdc, 0x07, 0x01);
        Command(fdc, 0x08);
        Assert.Equal(new byte[] { 0x71, 0x00 }, Result(fdc, 2));

        // Seek unit 0 to track 1
        Command(fdc, 0x0F, 0x00, 1);
        Assert.False(fdc.InterruptRequest);
        fdc.Advance(100_000);
        Assert.Equal(1, fdc.Cylinder(0));
        Command(fdc, 0x08);
        Assert.Equal(new byte[] { 0x20, 0x01 }, Result(fdc, 2));

        // Read ID with disk and motor on
        var dsk = DskImage.Load(CreateDsk(), writable: false);
        fdc.InsertDisk(0, dsk);
        fdc.SetMotor(true);
        Command(fdc, 0x4A, 0x00);
        var id1 = Result(fdc, 7);
        Assert.Equal(new byte[] { 0, 0, 0, 1, 0, 0xC1, 2 }, id1);
        Command(fdc, 0x4A, 0x00);
        var id2 = Result(fdc, 7);
        Assert.Equal(new byte[] { 0, 0, 0, 1, 0, 0xC2, 2 }, id2);

        // Overrun: the next byte is not serviced within its byte window.
        Command(fdc, 0x46, 0x00, 1, 0, 0xC1, 2, 0xC1, 0x2A, 0xFF);
        fdc.Advance(38 * Fdc765.CyclesPerByte);
        Assert.Equal(0xF0, fdc.ReadStatus());
        _ = fdc.ReadData();
        fdc.Advance(2 * Fdc765.CyclesPerByte);
        Assert.Equal(0xD0, fdc.ReadStatus());
        var overrun = Result(fdc, 7);
        Assert.Equal(0x40, overrun[0]);
        Assert.Equal(0x10, overrun[1]);
    }
}
