using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordFd5Tests
{
    [Fact]
    public void BoardDecodesOnlyConnectedPortAddressLines()
    {
        SordFd5 board = new(new byte[0x4000]);
        board.HostWrite(3, 0xc0);
        board.HostWrite(0, 0x55);
        Assert.Equal(0x55, board.In(0x1f));
        board.Out(0x2a, 0x80);
        board.Out(0x1b, 0xa6);
        Assert.Equal(0xa6, board.HostRead(0));
        Assert.Equal(board.In(0x30), board.In(0x3f));
        Assert.Equal(board.In(0), board.In(0x0e));
        board.Out(0x0f, 0x03); // FDC data register, A0 high.
        Assert.Equal(board.In(0), board.In(0x0c));
        board.Out(0x80, 0);
        Assert.False(board.Fdc.MotorOn);
        board.Out(0x4f, 0);
        Assert.True(board.Fdc.MotorOn);
        Assert.Equal(0xff, board.In(0x80));
    }

    [Fact]
    public void BoardRamMirrorsEach6116AndRestoresLegacyStates()
    {
        SordFd5 board = new(new byte[0x4000]);
        board.Write(0x4000, 0x11);
        board.Write(0x8000, 0x22);
        board.Write(0xc7ff, 0x33);
        Assert.Equal(0xff, board.Read(0x4000));
        Assert.Equal(0x22, board.Read(0xb800));
        Assert.Equal(0x33, board.Read(0xffff));
        var state = board.CaptureState();
        Assert.Equal(0x1000, state.Ram.Length);
        byte[] legacy = new byte[0xc000];
        legacy[0x4000] = 0x44;
        legacy[0x87ff] = 0x55;
        board.RestoreState(state with { Ram = legacy });
        Assert.Equal(0x44, board.Read(0x8800));
        Assert.Equal(0x55, board.Read(0xffff));
    }

    [Fact]
    public void DoubleSidedImageInterleavesHeadsWithinEachCylinder()
    {
        byte[] raw = new byte[327680];
        raw[4096] = 0x11; // Cylinder 0, head 1, sector 1.
        raw[8192] = 0x22; // Cylinder 1, head 0, sector 1.
        SordFd5DiskImage disk = new(raw, true);
        Assert.Equal(0x11, disk.ReadSector(0, 1, 1).Span[0]);
        Assert.Equal(0x22, disk.ReadSector(1, 0, 1).Span[0]);
        byte[] sector = new byte[256];
        sector[0] = 0x33;
        disk.WriteSector(1, 1, 1, sector);
        Assert.Equal(0x33, disk.ToArray()[12288]);
    }

    [Fact]
    public void ParallelInterfaceWorksWithoutDriveAndSurvivesItsRemoval()
    {
        SordM5Bus bus = new();
        bus.AttachPi5();
        var pi = bus.Pi5!;
        bus.Out(0x73, 0xc0);
        bus.Out(0x70, 0x55);
        Assert.Equal(0x55, pi.PeripheralReadData());
        pi.PeripheralWriteData(0xa6);
        var state = bus.CaptureState();
        Assert.Equal(0xa6, bus.In(0x70));
        bus.AttachFd5(new byte[0x4000]);
        Assert.Same(pi, bus.Pi5);
        bus.DetachFd5();
        Assert.Same(pi, bus.Pi5);
        bus.RestoreState(state);
        Assert.Equal(0xa6, bus.In(0x70));
        bus.DetachPi5();
        Assert.Equal(0xff, bus.In(0x70));
    }

    [Fact]
    public void ParallelHandshakeTracksBothDirections()
    {
        SordPi5 pi = new();
        pi.HostWrite(3, 0xc0);
        pi.HostWrite(0, 0x55);
        Assert.Equal(0, pi.PeripheralReadStatus() & 8); // OBF# asserted
        Assert.Equal(0x55, pi.PeripheralReadData());
        Assert.Equal(8, pi.PeripheralReadStatus() & 8); // ACK released OBF#
        pi.PeripheralWriteData(0xa6);
        Assert.Equal(4, pi.PeripheralReadStatus() & 4); // IBF
        Assert.Equal(0xa6, pi.HostRead(0));
        Assert.Equal(0, pi.PeripheralReadStatus() & 4);
    }

    [Theory]
    [InlineData(163840)]
    [InlineData(327680)]
    public void BoardCpuCopiesSectorAndRestoresDuringRead(int size)
    {
        List<byte> code = [];
        void Output(byte port, byte value) => code.AddRange([0x3e, value, 0xd3, port]);
        void TransferLoop(bool read)
        {
            code.AddRange([0x21, 0x00, 0x80, 0x06, 0x00]); // HL=8000, B=256
            code.AddRange([0xdb, 0x00, 0xe6, 0xe0, 0xfe, read ? (byte)0xe0 : (byte)0xa0, 0x20, 0xf8]);
            code.AddRange(read ? [0xdb, 0x01, 0x77, 0x23] : [0x7e, 0xd3, 0x01, 0x23]);
            code.AddRange([0x10, 0xf2]); // DJNZ to status poll
        }
        Output(0x40, 0);
        foreach (byte value in new byte[] { 0x46, 0, 0, 0, 1, 1, 1, 0x1b, 0xff }) Output(1, value);
        TransferLoop(true);
        for (int i = 0; i < 7; i++) code.AddRange([0xdb, 0x01]);
        foreach (byte value in new byte[] { 0x45, 0, 0, 0, 2, 1, 2, 0x1b, 0xff }) Output(1, value);
        TransferLoop(false);
        code.Add(0x76);
        byte[] rom = new byte[0x4000];
        code.CopyTo(rom);
        byte[] bytes = new byte[size];
        for (int i = 0; i < 256; i++) bytes[i] = (byte)(i ^ 0xa5);
        SordFd5DiskImage disk = new(bytes, true);
        SordFd5 board = new(rom);
        board.Fdc.Insert(0, disk);
        board.Advance(6500);
        var state = board.CaptureState();
        Assert.InRange(state.Fdc.Pio!.BufferIndex, 1, 255);
        board.Advance(100000);
        Assert.Equal(bytes.AsSpan(0, 256).ToArray(), Enumerable.Range(0x8000, 256).Select(a => board.Read((uint)a)));
        Assert.Equal(bytes.AsSpan(0, 256).ToArray(), disk.ReadSector(0, 0, 2).ToArray());
        disk.WriteSector(0, 0, 2, new byte[256]);
        board.RestoreState(state);
        board.Advance(100000);
        Assert.Equal(bytes.AsSpan(0, 256).ToArray(), disk.ReadSector(0, 0, 2).ToArray());
    }

    [Theory]
    [InlineData(0x01)]
    [InlineData(0x02)]
    [InlineData(0x04)]
    [InlineData(0x08)]
    public void DeviceSelectStatusCombinesAllFourPortBBits(byte device)
    {
        SordFd5 board = new(new byte[0x4000]);
        board.HostWrite(3, 0xc0);
        board.HostWrite(1, device);
        Assert.Equal(1, board.In(0x30) & 1);
        board.HostWrite(1, 0x80);
        Assert.Equal(2, board.In(0x30) & 3);
    }

    [Fact]
    public void BoardMapsRomRamAndControllerPorts()
    {
        byte[] rom = new byte[0x4000];
        rom[0x100] = 0x42;
        SordFd5 board = new(rom);
        board.Write(0x100, 0x11);
        board.Write(0x8000, 0x77);
        Assert.Equal(0x42, board.Read(0x100));
        Assert.Equal(0x77, board.Read(0x8000));
        Assert.Equal(0x80, board.In(0));
        board.Out(0x40, 0);
        Assert.True(board.Fdc.MotorOn);
        board.Advance(32);
        Assert.True(board.Fdc.MotorOn);
    }

    [Fact]
    public void HostPortsArePresentOnlyWhenBoardIsAttached()
    {
        SordM5Bus bus = new();
        Assert.Equal(0xFF, bus.In(0x70));
        bus.AttachFd5(new byte[0x4000]);
        bus.Out(0x73, 0x80);
        bus.Out(0x70, 0x55);
        Assert.Equal(0x55, bus.Fd5!.In(0x10));
        bus.DetachFd5();
        Assert.Equal(0xFF, bus.In(0x70));
    }

    [Fact]
    public void ModeTwoTransfersDataInBothDirections()
    {
        SordFd5 board = new(new byte[0x4000]);
        board.HostWrite(3, 0xC0); // 8255 mode 2, bidirectional port A.
        board.HostWrite(0, 0x55);
        Assert.Equal(0x55, board.In(0x10)); // ACK on PC6.
        board.Out(0x10, 0xA6); // STB on PC4.
        Assert.Equal(0xA6, board.HostRead(0));
    }
}
