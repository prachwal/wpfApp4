using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcCgaTests
{
    private static BuiltMachine Build()
    {
        var bios = new byte[65536];
        bios[0xFFF0] = 0xF4;
        return PcMachine.Create(new MachineProfile("cga", "8086", PcMachine.ClockHz, [], [], []), bios);
    }

    private static void Register(PcBus bus, byte register, byte value)
    {
        bus.Out(0x3D4, register);
        bus.Out(0x3D5, value);
    }

    [Theory]
    [InlineData((byte)0x09, true)]
    [InlineData((byte)0x08, false)]
    [InlineData((byte)0x0A, false)]
    [InlineData((byte)0x1A, false)]
    public void Retrace_ShouldFollowTheCharacterClockAndFixedSixteenLines(byte mode, bool fastClock)
    {
        var bus = (PcBus)Build().Machine.Bus;
        bus.Out(0x3D8, mode);
        Register(bus, 0, fastClock ? (byte)113 : (byte)56);
        Register(bus, 3, 0x2A); // MC6845 ignores the high nibble for vertical sync.
        Register(bus, 4, 31);
        Register(bus, 5, 6);
        Register(bus, 7, 28);
        Register(bus, 9, 7);
        bus.Advance(224 * 304 - 1);
        Assert.Equal(0, bus.In(0x3DA) & 8);
        bus.Advance(1);
        Assert.Equal(8, bus.In(0x3DA) & 8);
        bus.Advance(16 * 304 - 1);
        Assert.Equal(8, bus.In(0x3DA) & 8);
        bus.Advance(1);
        Assert.Equal(0, bus.In(0x3DA) & 8);
        bus.Advance((262 - 240) * 304);
        Assert.Equal(0, bus.In(0x3DA) & 8);
        bus.Advance(224 * 304);
        Assert.Equal(8, bus.In(0x3DA) & 8);
    }

    [Fact]
    public void TweakedText_ShouldDrawSplitBlocksFromCrtcGeometry()
    {
        var built = Build();
        var bus = (PcBus)built.Machine.Bus;
        bus.Out(0x3D8, 0x09);
        Register(bus, 0, 113);
        Register(bus, 1, 80);
        Register(bus, 4, 127);
        Register(bus, 6, 100);
        Register(bus, 9, 1);
        Register(bus, 12, 0);
        Register(bus, 13, 1);
        bus.Write(PcBus.VideoStart + 2, 0xDE);
        bus.Write(PcBus.VideoStart + 3, 0x1E);
        var video = (IPcGraphicsDisplay)built.Devices["video"];
        Assert.True(video.IsGraphics);
        var pixels = new byte[640 * 200];
        video.CopyGraphicsFrameTo(pixels);
        Assert.Equal(1, pixels[0]);
        Assert.Equal(14, pixels[4]);
        Assert.Equal(1, pixels[640]);
        Assert.Equal(14, pixels[644]);
        Assert.NotEqual(14, pixels[1284]);
    }

    [Fact]
    public void TweakedText_ShouldUseOptionalLocalFont()
    {
        var built = Build();
        var bus = (PcBus)built.Machine.Bus;
        var video = (PcVideo)built.Devices["video"];
        Assert.Throws<ArgumentException>(() => video.SetCgaFont(new byte[8]));
        var font = new byte[2048];
        font['A' * 8] = 0x80;
        video.SetCgaFont(font);
        bus.Out(0x3D8, 0x09);
        Register(bus, 1, 80);
        Register(bus, 6, 100);
        Register(bus, 9, 1);
        bus.Write(PcBus.VideoStart, (byte)'A');
        bus.Write(PcBus.VideoStart + 1, 0x1E);
        var pixels = new byte[640 * 200];
        video.CopyGraphicsFrameTo(pixels);
        Assert.Equal(14, pixels[0]);
        Assert.Equal(1, pixels[1]);
    }
}
