using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordFd5RomTests
{
    private static readonly string RomDirectory = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "sordm5"));

    [Fact]
    public void DriveReadyChangesInterruptOnlyWithSpinningMedia()
    {
        SordFd5 board = new(new byte[0x4000]);
        board.Out(0x40, 0);
        Assert.False(board.Fdc.InterruptRequest);
        board.Fdc.Insert(0, new SordFd5DiskImage(new byte[160 * 1024], writable: true));
        board.Advance(1);
        Assert.True(board.Fdc.InterruptRequest);
        board.Fdc.WriteData(0x08);
        Assert.Equal(0xc0, board.Fdc.ReadData());
        Assert.Equal(0, board.Fdc.ReadData());
        board.Out(0x40, 0);
        Assert.False(board.Fdc.InterruptRequest);

        var state = board.CaptureState();
        board.RestoreState(state with { MotorRemaining = 1 });
        board.Advance(1);
        Assert.True(board.Fdc.InterruptRequest);
        board.Fdc.WriteData(0x08);
        Assert.Equal(0xc8, board.Fdc.ReadData());
        Assert.Equal(0, board.Fdc.ReadData());
        board.Reset();
        Assert.False(board.Fdc.InterruptRequest);
        board.Out(0x40, 0);
        Assert.True(board.Fdc.InterruptRequest);
    }

    [Fact]
    public void OriginalFirmwareStartsAndAcknowledgesHostData()
    {
        string path = Path.Combine(RomDirectory, "fd5.rom");
        if (!File.Exists(path)) return;
        byte[] rom = File.ReadAllBytes(path);
        Assert.Equal(0x4000, rom.Length);
        SordFd5 board = new(rom);
        board.Advance(1_100_000);
        var startup = board.CaptureState();
        Assert.NotNull(startup.Fdc.Pio);
        Assert.Equal<byte>([0x03, 0xef, 0x03], startup.Fdc.Pio.Command.AsSpan(0, startup.Fdc.Pio.CommandLength).ToArray());

        // Release NMI and assert retry before sending the first command byte.
        board.HostWrite(3, 0xc0);
        board.HostWrite(1, 0xc0);
        board.HostWrite(0, 0x01);
        Assert.True(board.CaptureState().Ppi.ObfA);
        board.HostWrite(1, 0x80);
        board.HostWrite(1, 0xc0);
        board.Advance(100_000);

        var state = board.CaptureState();
        Assert.False(state.Ppi.ObfA);
        Assert.Equal(0x06, state.Control & 7);
    }

    [Theory]
    [InlineData(160)]
    [InlineData(320)]
    public void BasicFReachesTheDiskRequestAfterTheChannelHandshake(int sizeKiB)
    {
        string bios = Path.Combine(RomDirectory, "bios.rom");
        string basic = Path.Combine(RomDirectory, "basic-f.bin");
        string drive = Path.Combine(RomDirectory, "fd5.rom");
        if (!File.Exists(bios) || !File.Exists(basic) || !File.Exists(drive)) return;

        var machine = SordM5Machine.Create(File.ReadAllBytes(bios), File.ReadAllBytes(basic));
        machine.Bus.AttachFd5(File.ReadAllBytes(drive));
        var board = machine.Bus.Fd5!;
        board.Fdc.Insert(0, new SordFd5DiskImage(new byte[sizeKiB * 1024], writable: true));
        machine.Machine.Run(6_000_000, CancellationToken.None);

        Assert.Equal(0x3d, board.Interface.CaptureState().Data);
        Assert.True(board.Fdc.MotorOn);
        var pio = board.Fdc.CaptureState().Pio;
        Assert.NotNull(pio);
        Assert.NotEqual((byte)0x03, pio.Command[0]); // Firmware advanced past SPECIFY.
    }
}
