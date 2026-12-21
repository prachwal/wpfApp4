using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordFd5RomTests
{
    [Fact]
    public void OriginalFirmwareStartsAndAcknowledgesHostData()
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "sordm5", "fd5.rom"));
        if (!File.Exists(path)) return;
        byte[] rom = File.ReadAllBytes(path);
        Assert.Equal(0x4000, rom.Length);
        SordFd5 board = new(rom);
        board.Advance(1_100_000);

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
}
