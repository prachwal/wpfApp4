using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Grafika IBM CGA: 320×200 (2 bity/piksel), 640×200 (1 bit/piksel), przeplot banków 0000h/2000h, rejestry 3D8h/3D9h.
/// Źródło: wpf-app test/Emulation/WpfApp.Emu.Tests/Machines/PcVideoGraphicsTests.cs (przeniesione, asercje bez zmian);
/// tabela kolorów i rejestrów: IBM Color/Graphics Monitor Adapter Technical Reference (3D8h: bit 1 grafika, bit 2 czerń-biel,
/// bit 3 wideo, bit 4 640×200; 3D9h: bity 0–3 tło/kolor, bit 4 intensywność, bit 5 paleta).
/// </summary>
public sealed class PcVideoGraphicsTests
{
    private const int Width = ICgaGraphicsDisplay.GraphicsWidth;

    private static byte[] Frame(PcVideo video)
    {
        var frame = new byte[Width * ICgaGraphicsDisplay.GraphicsHeight];
        video.CopyGraphicsFrameTo(frame);
        return frame;
    }

    private static byte[] Pixels(byte[] frame, int x, int y, int count) => frame[((y * Width) + x)..((y * Width) + x + count)];

    private static PcVideo Graphics320(byte colorSelect = 0x20, byte mode = 0x0A)
    {
        var video = new PcVideo();
        for (uint offset = 0; offset < PcVideo.MemorySize; offset++) video.Write(offset, 0); // the BIOS clears VRAM when it sets a graphics mode
        video.SetCgaMode(mode);
        video.SetCgaColorSelect(colorSelect);
        return video;
    }

    [Fact]
    public void Mode320_ShouldDecodeFourPixelsPerByte_MostSignificantFirst_AndDoubleThemHorizontally()
    {
        var video = Graphics320(); // 3D9h = 20h: palette 1 (cyan, magenta, white), no intensity, background black
        video.Write(0, 0b11_10_01_00);
        video.IsGraphics.Should().BeTrue();
        Pixels(Frame(video), 0, 0, 8).Should().Equal(7, 7, 5, 5, 3, 3, 0, 0);
    }

    [Fact]
    public void Mode320_ShouldInterleaveEvenLinesAtBank0AndOddLinesAtBank2000h()
    {
        var video = Graphics320();
        video.Write(0x0000, 0b00_01_10_11); // line 0
        video.Write(0x2000, 0b11_10_01_00); // line 1
        video.Write(80, 0xFF);              // line 2 (even bank, second row)
        video.Write(0x2000 + 80, 0x55);     // line 3
        var frame = Frame(video);
        Pixels(frame, 0, 0, 8).Should().Equal(0, 0, 3, 3, 5, 5, 7, 7);
        Pixels(frame, 0, 1, 8).Should().Equal(7, 7, 5, 5, 3, 3, 0, 0);
        Pixels(frame, 0, 2, 8).Should().Equal(7, 7, 7, 7, 7, 7, 7, 7);
        Pixels(frame, 0, 3, 8).Should().Equal(3, 3, 3, 3, 3, 3, 3, 3);
        Pixels(frame, 8, 0, 8).Should().Equal(0, 0, 0, 0, 0, 0, 0, 0); // untouched memory
    }

    [Fact]
    public void Mode320_ShouldReachTheLastByteOfTheLastLine()
    {
        var video = Graphics320();
        video.Write(0x2000 + (99 * 80) + 79, 0b00_00_00_11); // line 199, last pixel = colour 3
        var frame = Frame(video);
        frame[(199 * Width) + 638].Should().Be(7);
        frame[(199 * Width) + 639].Should().Be(7);
    }

    [Theory]
    [InlineData(0x00, 6, 4, 2, 0)]     // palette 0: brown (RGBI 6), red, green; background black
    [InlineData(0x10, 14, 12, 10, 0)]  // intensity bit adds 8: yellow, light red, light green
    [InlineData(0x01, 6, 4, 2, 1)]     // background colour from bits 0-3: blue
    [InlineData(0x20, 7, 5, 3, 0)]     // palette 1: white, magenta, cyan
    [InlineData(0x30, 15, 13, 11, 0)]  // the BIOS default 30h: palette 1 with intensity = light cyan, light magenta, bright white
    [InlineData(0x3C, 15, 13, 11, 12)] // palette 1 + intensity + light red background
    public void Mode320_ShouldApplyTheColourSelectRegister(int colorSelect, int c3, int c2, int c1, int background)
    {
        var video = Graphics320((byte)colorSelect);
        video.Write(0, 0b11_10_01_00);
        Pixels(Frame(video), 0, 0, 8).Should().Equal((byte)c3, (byte)c3, (byte)c2, (byte)c2, (byte)c1, (byte)c1, (byte)background, (byte)background);
    }

    [Fact]
    public void Mode320_BlackAndWhiteBit_ShouldSelectTheCyanRedWhitePalette()
    {
        var video = Graphics320(colorSelect: 0x00, mode: 0x0E); // mode 5
        video.Write(0, 0b11_10_01_00);
        Pixels(Frame(video), 0, 0, 8).Should().Equal(7, 7, 4, 4, 3, 3, 0, 0);
    }

    [Fact]
    public void Mode640_ShouldDecodeEightPixelsPerByte_FirstPixelInTheHighBit()
    {
        var video = new PcVideo();
        video.SetCgaMode(0x1E);
        video.SetCgaColorSelect(0x0F);
        video.Write(0, 0x80);
        video.Write(79, 0x01);
        video.Write(0x2000, 0xFF); // odd line
        var frame = Frame(video);
        Pixels(frame, 0, 0, 8).Should().Equal(15, 0, 0, 0, 0, 0, 0, 0);
        frame[639].Should().Be(15);
        frame[638].Should().Be(0);
        Pixels(frame, 0, 1, 8).Should().Equal(15, 15, 15, 15, 15, 15, 15, 15);
    }

    [Fact]
    public void Mode640_ShouldUseTheLowBitsOfTheColourSelectAsForeground()
    {
        var video = new PcVideo();
        video.SetCgaMode(0x1E);
        video.SetCgaColorSelect(0x3A); // foreground 10 (light green)
        video.Write(0, 0xFF);
        Pixels(Frame(video), 0, 0, 8).Should().Equal(10, 10, 10, 10, 10, 10, 10, 10);
    }

    [Fact]
    public void LeavingGraphics_ShouldRestoreTheTextCellsFromTheSameMemory()
    {
        var video = new PcVideo();
        video.Write(0, (byte)'A');
        video.Write(1, 0x1E);
        video.TextCells[0].Should().Be((byte)'A');

        video.SetCgaMode(0x0A);
        video.Write(0, 0x55);                          // pixel data over the former text cell
        video.TextCells[0].Should().Be((byte)'A');     // the text view is not touched while graphics is active

        video.SetCgaMode(0x29);                        // back to 80x25 text
        video.IsGraphics.Should().BeFalse();
        video.TextCells[0].Should().Be(0x55);
        video.Attributes[0].Should().Be(0x1E);
    }

    [Fact]
    public void BlankedVideo_ShouldProduceAnEmptyGraphicsFrame()
    {
        var video = Graphics320();
        video.Write(0, 0xFF);
        video.SetVideoEnabled(false, enabled: false); // 3D8h bit 3 = 0
        Frame(video).Should().OnlyContain(index => index == 0);
    }

    [Fact]
    public void FrameVersion_ShouldChangeOnPixelWritesModeAndColourChanges()
    {
        var video = Graphics320();
        var version = video.FrameVersion;
        video.Write(100, 0x12);
        video.FrameVersion.Should().NotBe(version);
        version = video.FrameVersion;
        video.SetCgaColorSelect(0x00);
        video.FrameVersion.Should().NotBe(version);
        version = video.FrameVersion;
        video.SetCgaMode(0x1E);
        video.FrameVersion.Should().NotBe(version);
    }

    [Fact]
    public void Ports_ShouldSwitchModeAndColourAndDrawThroughTheBus()
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        var built = PcMachine.Create(new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []), bios);
        var bus = (PcBus)built.Machine.Bus;
        var video = (PcVideo)built.Devices["video"];

        bus.Out(0x3D8, 0x0A);                       // 320×200 graphics, video on
        bus.Out(0x3D9, 0x20);                       // palette 1
        bus.Write(PcBus.VideoStart, 0xE4);          // even line 0
        bus.Write(PcBus.VideoStart + 0x2000, 0x1B); // odd line 1
        var frame = Frame(video);
        Pixels(frame, 0, 0, 8).Should().Equal(7, 7, 5, 5, 3, 3, 0, 0);
        Pixels(frame, 0, 1, 8).Should().Equal(0, 0, 3, 3, 5, 5, 7, 7);

        bus.Out(0x3D8, 0x02);                       // video bit 3 off: picture blanked
        Frame(video).Should().OnlyContain(index => index == 0);
    }

    [Fact]
    public void Program_ShouldSwitchToGraphicsThroughThePortsAndDrawThroughTheBus()
    {
        // mov dx,3D8h; mov al,0Ah; out dx,al; mov dx,3D9h; mov al,30h; out dx,al; mov ax,0B800h; mov es,ax;
        // mov byte es:[0],0E4h; mov byte es:[2000h],1Bh; hlt
        byte[] program =
        [
            0xBA, 0xD8, 0x03, 0xB0, 0x0A, 0xEE, 0xBA, 0xD9, 0x03, 0xB0, 0x20, 0xEE, 0xB8, 0x00, 0xB8, 0x8E, 0xC0,
            0x26, 0xC6, 0x06, 0x00, 0x00, 0xE4, 0x26, 0xC6, 0x06, 0x00, 0x20, 0x1B, 0xF4
        ];
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0x90);
        program.CopyTo(bios, 0);
        new byte[] { 0xEA, 0x00, 0x00, 0x00, 0xF0 }.CopyTo(bios, 0xFFF0);
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        var built = PcMachine.Create(profile, bios);

        built.Machine.Run(5_000, CancellationToken.None);

        var video = (PcVideo)built.Devices["video"];
        video.IsGraphics.Should().BeTrue();
        var frame = Frame(video);
        Pixels(frame, 0, 0, 8).Should().Equal(7, 7, 5, 5, 3, 3, 0, 0);
        Pixels(frame, 0, 1, 8).Should().Equal(0, 0, 3, 3, 5, 5, 7, 7);
    }
}
