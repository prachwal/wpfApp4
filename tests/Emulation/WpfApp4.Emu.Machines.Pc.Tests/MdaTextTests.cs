using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// MDA (monochromatyczny adapter tekstowy, 3B4h–3BFh, pamięć B0000h–B0FFFh): tekst 80×25, pary znak/atrybut, start address, wideo wyłączone.
/// Źródło: wpf-app test/Emulation/WpfApp.Emu.Tests/Video/MdaTextTests.cs (przeniesione); atrybuty wg IBM MDA Technical Reference:
/// 00h – niewidoczny (czarny na czarnym), 01h – podkreślenie, 07h – normalny, 0Fh – jasny, 70h – wideo odwrócone (czarny na jasnym),
/// bit 7 – miganie. Port 3B8h (rejestr trybu MDA): bit 3 = wideo włączone, bit 5 = miganie (zamiast intensywności tła).
/// Znormalizowana wartość (<see cref="PcVideo.CopyAttributesTo"/>): bity 0–3 kolor pierwszoplanowy, 4–6 tło, 0x100 miganie, 0x200 podkreślenie.
/// </summary>
public sealed class MdaTextTests
{
    private static (PcBus Bus, PcVideo Video) BuildMda()
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        var built = PcMachine.Create(new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []), bios, new PcHardware(MdaAdapter: true, DriveB: false));
        return ((PcBus)built.Machine.Bus, (PcVideo)built.Devices["video"]);
    }

    [Fact]
    public void Geometry_ShouldBe80By25CellsIn4KiBOfMonochromeMemory()
    {
        PcVideo.Columns.Should().Be(80);
        PcVideo.Rows.Should().Be(25);
        PcVideo.MonochromeMemorySize.Should().Be(0x1000);
    }

    [Fact]
    public void Cells_ShouldMapCharacterAndAttributeBytesPerCell()
    {
        var video = new PcVideo();
        video.WriteMonochrome(0, (byte)'A');
        video.WriteMonochrome(1, 0x07);
        video.WriteMonochrome(3998, (byte)'Q');                  // ostatnia komórka: bajt (24 × 80 + 79) × 2
        video.WriteMonochrome(3999, 0x0F);

        var cells = new byte[2000];
        var attributes = new ushort[2000];
        video.CopyFrameTo(cells, attributes);
        cells[0].Should().Be((byte)'A');
        attributes[0].Should().Be(0x07);
        cells[1999].Should().Be((byte)'Q');
        attributes[1999].Should().Be(0x0F);
    }

    [Fact]
    public void MdaMemory_ShouldBeAtB0000AndHideTheCgaWindow()
    {
        var (bus, _) = BuildMda();

        bus.Write(PcBus.MonochromeVideoStart, (byte)'M');
        bus.Read(PcBus.MonochromeVideoStart).Should().Be((byte)'M');
        bus.Read(PcBus.VideoStart).Should().Be(0xFF);
    }

    [Fact]
    public void StartAddress_ShouldOffsetTheFirstCell()
    {
        var video = new PcVideo();
        video.WriteMonochrome(2, (byte)'Z');                     // komórka 1
        video.SelectAdapter(true, 1);
        var cells = new byte[2000];
        video.CopyTextCellsTo(cells);
        cells[0].Should().Be((byte)'Z');
    }

    [Fact]
    public void NormalAndHighIntensity_ShouldSelectForegroundWithoutBackground()
    {
        var video = new PcVideo();
        video.WriteMonochrome(1, 0x07);
        video.WriteMonochrome(3, 0x0F);
        var attributes = new ushort[2000];
        video.CopyAttributesTo(attributes);
        attributes[0].Should().Be(0x07);
        attributes[1].Should().Be(0x0F);
    }

    [Fact]
    public void Underline_ShouldSetTheUnderlineFlagOnTopOfTheNormalForeground()
    {
        var video = new PcVideo();
        video.WriteMonochrome(1, 0x01);
        var attributes = new ushort[2000];
        video.CopyAttributesTo(attributes);
        attributes[0].Should().Be(0x207);
    }

    [Fact]
    public void Blink_ShouldSetTheBlinkFlagFromBit7()
    {
        var video = new PcVideo();
        video.WriteMonochrome(1, 0x87);
        var attributes = new ushort[2000];
        video.CopyAttributesTo(attributes);
        attributes[0].Should().Be(0x107);
    }

    [Fact]
    public void ModeRegister3B8_BlinkBitOff_ShouldReadBit7AsBackgroundIntensity()
    {
        var (bus, video) = BuildMda();
        bus.Out(0x3B8, 0x09);                                   // wideo włączone, bez migania
        bus.Write(PcBus.MonochromeVideoStart + 1, 0x87);
        var attributes = new ushort[2000];
        video.CopyAttributesTo(attributes);
        attributes[0].Should().Be(0x87);                        // bit 7 to jasne tło, nie miganie
    }

    [Fact]
    public void ModeRegister3B8_VideoBitOff_ShouldBlankTheCells()
    {
        var (bus, video) = BuildMda();
        bus.Write(PcBus.MonochromeVideoStart, (byte)'A');
        bus.Out(0x3B8, 0x01);                                   // bit 3 = 0: wideo wyłączone
        var cells = new byte[2000];
        video.CopyTextCellsTo(cells);
        cells.Should().OnlyContain(cell => cell == (byte)' ');
    }

    [Fact]
    public void VideoDisabled_ShouldBlankTheCells()
    {
        var video = new PcVideo();
        video.WriteMonochrome(0, (byte)'A');
        video.SetVideoEnabled(true, enabled: false);
        var cells = new byte[2000];
        video.CopyTextCellsTo(cells);
        cells.Should().OnlyContain(cell => cell == (byte)' ');
    }

    [Fact]
    public void ReverseVideo_Attribute70h_ShouldBeBlackOnLight()
    {
        var video = new PcVideo();
        video.WriteMonochrome(1, 0x70);
        var attributes = new ushort[2000];
        video.CopyAttributesTo(attributes);
        attributes[0].Should().Be(0x70);
    }

    [Fact]
    public void NonDisplay_Attribute00h_ShouldBeBlackOnBlack()
    {
        var video = new PcVideo();
        video.WriteMonochrome(1, 0x00);
        var attributes = new ushort[2000];
        video.CopyAttributesTo(attributes);
        attributes[0].Should().Be(0x00);
    }
}
