using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// MCGA of the PS/2 Model 25/30. Every expectation cites IBM PS/2 Model 25 Technical Reference (June 1987), "Video Subsystem" (TR, page 1-xx).
/// The PDF text has "3Dx" scanned as "30x" (hex 308 = 3D8h).
/// </summary>
public sealed class McgaAdapterTests
{
    private static void SetMode(McgaAdapter mcga, byte cgaMode, byte border, byte index10, byte extended = 0)
    {
        mcga.Out(0x3D4, 0x10); mcga.Out(0x3D5, index10);
        mcga.Out(0x3D8, cgaMode); mcga.Out(0x3D9, border); mcga.Out(0x3DD, extended);
    }

    private static byte[] Frame(McgaAdapter mcga)
    {
        byte[] indices = new byte[mcga.RasterWidth * mcga.RasterHeight];
        mcga.CopyGraphicsFrameTo(indices);
        return indices;
    }

    [Fact]
    public void Ports_AreTheDocumentedOnes_AndNoVgaPorts()
    {
        var mcga = new McgaAdapter();
        // TR 1-44: 3D4h/3D5h; 1-53: 3D8h-3DFh and 3C6h-3C9h. The MCGA has no sequencer/graphics/attribute controller.
        mcga.Ports.Should().BeEquivalentTo([new PortRange(0x3C6, 0x3C9), new PortRange(0x3D4, 0x3DF)]);
        mcga.In(0x3C4).Should().Be(0xFF);
    }

    [Theory]
    [InlineData(0x00, 0x30, 0x18, 0, McgaMode.Text)]            // Figure 1-50 / 1-49: modes 0,1 (3D8h = 28h bit 1 clear)
    [InlineData(0x29, 0x30, 0x18, 0, McgaMode.Text)]            // modes 2,3
    [InlineData(0x0A, 0x30, 0x18, 0, McgaMode.Cga320x200x4)]    // modes 4,5: 3D8h = 0Ah (bit 1)
    [InlineData(0x18, 0x3F, 0x18, 0, McgaMode.Cga640x200x2)]    // mode 6: 3D8h = 18h (bit 4)
    [InlineData(0x18, 0x3F, 0x1A, 0, McgaMode.Mcga640x480x2)]   // mode 11: index 10h = 1Ah (bit 1)
    [InlineData(0x08, 0x30, 0x19, 0x04, McgaMode.Mcga320x200x256)] // mode 13: 3D8h = 08h, index 10h = 19h (bit 0), 3DDh = 04h
    public void Mode_FollowsTheInitializationTables_OfFigures_1_49_And_1_50(byte cgaMode, byte border, byte index10, byte extended, McgaMode expected)
    {
        var mcga = new McgaAdapter();
        SetMode(mcga, cgaMode, border, index10, extended);

        mcga.Mode.Should().Be(expected);
    }

    [Fact]
    public void Mode13_NeedsBothIndex10Bit0_AndExtendedModeBit2()
    {
        var mcga = new McgaAdapter();
        SetMode(mcga, 0x08, 0x30, 0x19, 0x00);   // TR 1-49: "Bit 2 in the Extended Mode Control register must also be set"

        mcga.Mode.Should().NotBe(McgaMode.Mcga320x200x256);
    }

    [Fact]
    public void Index10_ReadsComputedSignals_NotTheWrittenValue()
    {
        var mcga = new McgaAdapter();
        SetMode(mcga, 0x08, 0x30, 0x19, 0x04);
        mcga.Out(0x3D4, 0x10);

        // Figure 1-38: bit 4 clock, bit 2 double-scan, bit 0 mode 13 (3D8h bit 0 = 0, so bit 7 = 0; 320 wide, so bit 5 = 0).
        mcga.In(0x3D5).Should().Be(0x15);

        SetMode(mcga, 0x29, 0x30, 0x18);
        mcga.Out(0x3D4, 0x10);
        // text: bit 7 (80x25), bit 5 (640 wide), bit 4, bit 3 (alpha).
        mcga.In(0x3D5).Should().Be(0xB8);
    }

    [Fact]
    public void Index10_InhibitWrite_BlocksHorizontalAndVerticalRegisters()
    {
        var mcga = new McgaAdapter();
        mcga.Out(0x3D4, 0x00); mcga.Out(0x3D5, 0x38);
        mcga.Out(0x3D4, 0x10); mcga.Out(0x3D5, 0x98);   // TR 1-48: bit 7 = Inhibit Write
        mcga.Out(0x3D4, 0x00); mcga.Out(0x3D5, 0x10);

        mcga.Register(0x00).Should().Be(0x38);
        mcga.Out(0x3D4, 0x0C); mcga.Out(0x3D5, 0x01);     // start of screen is not a horizontal/vertical register
        mcga.Register(0x0C).Should().Be(0x01);
    }

    [Fact]
    public void Index01_IsInitializedTo27h_AndIndexRegisterHasSixBits()
    {
        var mcga = new McgaAdapter();
        mcga.Out(0x3D4, 0x41);   // TR 1-44: bits 7,6 reserved; index = 01h

        mcga.In(0x3D4).Should().Be(0x01);
        mcga.In(0x3D5).Should().Be(0x27);   // TR 1-45
    }

    [Fact]
    public void Index12_ReadsDisplaySense_WhenInterruptControlBit7IsSet()
    {
        var mcga = new McgaAdapter();
        mcga.Out(0x3D4, 0x12);
        mcga.In(0x3D5).Should().Be(0x46);
        mcga.Out(0x3D4, 0x11); mcga.Out(0x3D5, 0xB0);   // TR 1-50, 1-51: bit 7 tri-states, selects Display Sense
        mcga.Out(0x3D4, 0x12);

        mcga.In(0x3D5).Should().Be(McgaAdapter.DisplaySense);
    }

    [Fact]
    public void Pel_PaletteReadWrite_FollowsRedGreenBlueSequence_WithAutoIncrement()
    {
        var mcga = new McgaAdapter();
        mcga.Out(0x3C8, 0x80);
        foreach (byte value in (ReadOnlySpan<byte>)[0x3F, 0x15, 0xFF, 0x01, 0x02, 0x03]) mcga.Out(0x3C9, value);   // TR 1-60, 1-61: 6 bits, R,G,B, burst
        mcga.In(0x3C8).Should().Be(0x82);

        mcga.Out(0x3C7, 0x80);
        mcga.In(0x3C7).Should().Be(0x03);   // Figure 1-47: 11 = read cycle
        byte[] read = [mcga.In(0x3C9), mcga.In(0x3C9), mcga.In(0x3C9), mcga.In(0x3C9), mcga.In(0x3C9), mcga.In(0x3C9)];
        read.Should().Equal(0x3F, 0x15, 0x3F, 0x01, 0x02, 0x03);

        mcga.Out(0x3C8, 0x00);
        mcga.In(0x3C7).Should().Be(0x00);   // write cycle
    }

    [Fact]
    public void Palette_StartsWithTheSixteenCompatibilityColours_OfFigure_1_51()
    {
        var mcga = new McgaAdapter();
        uint[] palette = new uint[McgaAdapter.DacEntries];
        mcga.CopyDacPaletteTo(palette);

        palette[0].Should().Be(0xFF000000);
        palette[6].Should().Be(0xFFAA5500, "brown is 2Ah/15h/00h: 6-bit 2Ah = AAh, 15h = 55h");
        palette[15].Should().Be(0xFFFFFFFF);
    }

    [Fact]
    public void PelMask_IsFFAfterReset_AndReadsBack_ButIsNotApplied()
    {
        var mcga = new McgaAdapter();
        mcga.In(0x3C6).Should().Be(0xFF);   // TR 1-60
        SetMode(mcga, 0x08, 0x30, 0x19, 0x04);
        mcga.WriteMemory(0xA0000, 0x77);
        mcga.Out(0x3C6, 0x0F);

        mcga.In(0x3C6).Should().Be(0x0F);
        Frame(mcga)[0].Should().Be(0x77, "mask operations are not supported on the Type 8525 (TR 1-60)");
    }

    [Fact]
    public void Mode13_ShowsOneByteAtA0000PerPel_Linear()
    {
        var mcga = new McgaAdapter();
        SetMode(mcga, 0x08, 0x30, 0x19, 0x04);
        mcga.WriteMemory(0xA0000, 0x12);
        mcga.WriteMemory(0xA0000 + 319, 0x34);
        mcga.WriteMemory(0xA0000 + 320, 0x56);   // TR Figure 1-29: PEL bytes from A0000h, 64000 bytes

        mcga.RasterWidth.Should().Be(320);
        mcga.RasterHeight.Should().Be(200);
        byte[] frame = Frame(mcga);
        frame[0].Should().Be(0x12);
        frame[319].Should().Be(0x34);
        frame[320].Should().Be(0x56);
    }

    [Fact]
    public void Mode11_IsOneBitPerPel_80BytesPerLine_480Lines_WithBorderColourAsForeground()
    {
        var mcga = new McgaAdapter();
        SetMode(mcga, 0x18, 0x3F, 0x1A);   // Figure 1-50, mode 11; 3D9h = 3Fh: border colour 0Fh
        mcga.WriteMemory(0xA0000 + 80 * 479, 0x80);   // TR 1-43: 38400 bytes at A0000h, MSB is the first PEL

        mcga.RasterWidth.Should().Be(640);
        mcga.RasterHeight.Should().Be(480);
        mcga.ScanLines.Should().Be(480);
        byte[] frame = Frame(mcga);
        frame[479 * 640].Should().Be(0x0F);
        frame[479 * 640 + 1].Should().Be(0);
    }

    [Fact]
    public void Mode6AndMode11_BwBit_SelectsPaletteAddress07_ForForeground()
    {
        var mcga = new McgaAdapter();
        SetMode(mcga, 0x1C, 0x3F, 0x1A);   // 3D8h bit 2 (B&W) set: TR 1-54 "palette addresses 00 and 07"
        mcga.WriteMemory(0xA0000, 0x80);

        Frame(mcga)[0].Should().Be(0x07);
    }

    [Fact]
    public void Mode6_UsesInterleavedScanLinesAtB8000()
    {
        var mcga = new McgaAdapter();
        SetMode(mcga, 0x18, 0x3F, 0x18);
        mcga.WriteMemory(0xB8000, 0x80);
        mcga.WriteMemory(0xB8000 + 0x2000, 0x40);   // TR Figure 1-28: even lines at B8000h, odd lines at BA000h

        mcga.RasterWidth.Should().Be(640);
        mcga.RasterHeight.Should().Be(200);
        byte[] frame = Frame(mcga);
        frame[0].Should().Be(0x0F);
        frame[640 + 1].Should().Be(0x0F);
        frame[640].Should().Be(0);
    }

    [Fact]
    public void Modes4And5_MapColoursThroughTheBorderControlRegister_OfFigure_1_44()
    {
        var mcga = new McgaAdapter();
        SetMode(mcga, 0x0A, 0x30, 0x18);   // 3D9h = 30h: set 1 (bit 5) and intensified (bit 4); border colour 0
        mcga.WriteMemory(0xB8000, 0b00_01_10_11);

        byte[] frame = Frame(mcga);
        frame.Take(4).Should().Equal(0x00, 0x0B, 0x0D, 0x0F);   // background, 0Bh, 0Dh, 0Fh (colour set 1, intensified)

        SetMode(mcga, 0x0A, 0x00, 0x18);   // colour set 0, not intensified
        Frame(mcga).Take(4).Should().Equal(0x00, 0x02, 0x04, 0x06);
    }

    [Fact]
    public void Text_ComesFromB8000_CharacterThenAttribute_WithBlink()
    {
        var mcga = new McgaAdapter();
        mcga.WriteMemory(0xB8000, (byte)'A');
        mcga.WriteMemory(0xB8001, 0x9E);

        byte[] cells = new byte[2000];
        ushort[] attributes = new ushort[2000];
        mcga.CopyFrameTo(cells, attributes);   // reset state: 3D8h = 29h, bit 5 = blink (TR 1-54)

        cells[0].Should().Be((byte)'A');
        attributes[0].Should().Be((ushort)(0x1E | PcVideo.BlinkAttributeBit));

        mcga.Out(0x3D8, 0x09);   // blink off: bit 7 selects backgrounds 8-15 (TR 1-39)
        mcga.CopyFrameTo(cells, attributes);
        attributes[0].Should().Be(0x9E);
    }

    [Fact]
    public void Text_StartOfScreen_CountsCells()
    {
        var mcga = new McgaAdapter();
        mcga.WriteMemory(0xB8000 + 2 * 80, (byte)'Z');
        mcga.WriteMemory(0xB8000 + 2 * 80 + 1, 0x07);
        mcga.Out(0x3D4, 0x0C); mcga.Out(0x3D5, 0x00);
        mcga.Out(0x3D4, 0x0D); mcga.Out(0x3D5, 80);   // TR 1-48: start of screen high/low

        mcga.TextCells[0].Should().Be((byte)'Z');
    }

    [Fact]
    public void Memory_Windows_Share64KiB_AndTextWindowIsHalfOfIt()
    {
        var mcga = new McgaAdapter();
        mcga.WriteMemory(0xB8000, 0x5A);

        mcga.ReadMemory(0xB8000).Should().Be(0x5A);
        mcga.ReadMemory(0xA8000).Should().Be(0x5A, "the 64 KiB buffer is one memory: font area A0000h-A7FFFh, text buffer in the other half (TR Figure 1-52)");
        McgaAdapter.Owns(0xB7FFF).Should().BeFalse();
        McgaAdapter.Owns(0xC0000).Should().BeFalse();
    }

    [Fact]
    public void Status_ReportsVerticalSyncAndBlanking_AndFollowsTheClock()
    {
        var mcga = new McgaAdapter();
        bool sawVsync = false;
        bool sawBlankOff = false;
        for (int step = 0; step < 4000; step++)
        {
            mcga.Advance(100);
            byte status = mcga.In(0x3DA);
            sawVsync |= (status & 0x08) != 0;
            sawBlankOff |= (status & 0x01) == 0;
            (status & ~0x09).Should().Be(0, "only bits 0 and 3 are defined (TR Figure 1-45)");
        }

        sawVsync.Should().BeTrue();
        sawBlankOff.Should().BeTrue();
    }

    [Fact]
    public void Bus_MapsMcga_AndSaysNoToMdaPorts_AndRefusesSaveState()
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        var built = PcMachine.Create(new MachineProfile("mcga", "8086", 8_000_000, [], [], []), bios, new PcHardware(DriveB: false, McgaAdapter: true));
        var bus = (PcBus)built.Machine.Bus;

        bus.Mcga.Should().NotBeNull();
        built.Devices["video"].Should().BeSameAs(bus.Mcga);
        bus.Write(0xA0000, 0x42);
        bus.Read(0xA0000).Should().Be(0x42);
        bus.Out(0x3C8, 0x10);
        bus.In(0x3C8).Should().Be(0x10);
        bus.In(0x3B4).Should().Be(0xFF);
        bus.SaveStateSupported.Should().BeFalse();
    }

    [Fact]
    public void Bus_RefusesMcgaTogetherWithAnotherVideoAdapter()
    {
        var bios = new byte[0x10000];
        var profile = new MachineProfile("mcga", "8086", PcMachine.ClockHz, [], [], []);

        FluentActions.Invoking(() => PcMachine.Create(profile, bios, new PcHardware(McgaAdapter: true, EgaAdapter: true))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => PcMachine.Create(profile, bios, new PcHardware(McgaAdapter: true, MdaAdapter: true))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Sw1_ReportsCga80x25_WithoutOptionRom_AndEgaStyleBitsWithIt()
    {
        PcSwitches.Sw1(new PcHardware(McgaAdapter: true)).Should().Be((byte)(0x2D | 0x40));
        PcSwitches.Sw1(new PcHardware(McgaAdapter: true), egaOptionRom: true).Should().Be((byte)(0x0D | 0x40));
    }

    [Fact]
    public void Reset_RestoresTheRegistersAndTextBuffer()
    {
        var mcga = new McgaAdapter();
        SetMode(mcga, 0x08, 0x30, 0x19, 0x04);
        mcga.Out(0x3C6, 0x01);
        mcga.Reset();

        mcga.Mode.Should().Be(McgaMode.Text);
        mcga.In(0x3C6).Should().Be(0xFF);
        mcga.ReadMemory(0xB8000).Should().Be((byte)' ');
    }
    [Fact]
    public void Text40_ShowsEachCellTwice_AndTheLastOf40Columns()
    {
        var mcga = new McgaAdapter();
        mcga.Out(0x3D8, 0x28);   // TR 1-54: bit 0 = 0 selects 40 columns (modes 0 and 1)
        mcga.WriteMemory(0xB8000, (byte)'A');
        mcga.WriteMemory(0xB8001, 0x07);
        mcga.WriteMemory(0xB8000 + (24 * 40 + 39) * 2, (byte)'Z');
        mcga.WriteMemory(0xB8000 + (24 * 40 + 39) * 2 + 1, 0x17);

        byte[] cells = new byte[2000];
        ushort[] attributes = new ushort[2000];
        mcga.CopyFrameTo(cells, attributes);

        cells[0].Should().Be((byte)'A');
        cells[1].Should().Be((byte)'A');
        cells[24 * 80 + 78].Should().Be((byte)'Z');
        cells[24 * 80 + 79].Should().Be((byte)'Z');
        attributes[24 * 80 + 79].Should().Be(0x17);
    }

    [Fact]
    public void Text_WithVideoDisabled_ShowsBlankCells()
    {
        var mcga = new McgaAdapter();
        mcga.WriteMemory(0xB8000, (byte)'A');
        mcga.Out(0x3D8, 0x21);   // TR 1-54: bit 3 = 0 turns the video off

        mcga.TextCells[0].Should().Be((byte)' ');
    }

    [Fact]
    public void Dac_ExpandsSixBitComponentsToEightBits_AndIgnoresBits7And6()
    {
        var mcga = new McgaAdapter();
        mcga.Out(0x3C8, 0x80);
        foreach (byte value in (ReadOnlySpan<byte>)[0x3F, 0x20, 0x00, 0x7F, 0xC0, 0x01]) mcga.Out(0x3C9, value);   // TR Figure 1-48: bits 7,6 not used

        uint[] palette = new uint[McgaAdapter.DacEntries];
        mcga.CopyDacPaletteTo(palette);

        palette[0x80].Should().Be(0xFFFF8200u, "6-bit 3Fh = FFh, 20h = 82h, 00h = 00h");
        palette[0x81].Should().Be(0xFFFF0004u, "7Fh keeps 3Fh, C0h keeps 00h, 01h = 04h");
    }

    /// <summary>
    /// Random video memory against a reference written from the TR alone (Figures 1-25, 1-28, 1-29, 1-43, 1-44): mode 4/5 and 6 take even lines from B8000h and odd lines from BA000h,
    /// 80 bytes per line; mode 11 is 80 bytes per line linear from A0000h; mode 13 is one byte per PEL from A0000h. The mask of the PEL register is not applied (TR 1-60).
    /// </summary>
    [Theory]
    [InlineData(0x0A, 0x30, 0x18, 0x00, 320, 200)]
    [InlineData(0x0A, 0x05, 0x18, 0x00, 320, 200)]
    [InlineData(0x18, 0x3C, 0x18, 0x00, 640, 200)]
    [InlineData(0x1C, 0x3C, 0x18, 0x00, 640, 200)]
    [InlineData(0x18, 0x3A, 0x1A, 0x00, 640, 480)]
    [InlineData(0x08, 0x30, 0x19, 0x04, 320, 200)]
    public void Graphics_MatchesAnIndependentReference_OnRandomMemory(byte cgaMode, byte border, byte index10, byte extended, int width, int height)
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var random = new Random(seed * 7919 + cgaMode);
            var mcga = new McgaAdapter();
            byte[] vram = new byte[0x10000];
            random.NextBytes(vram);
            bool linear = width == 640 && height == 480 || width == 320 && cgaMode == 0x08;
            int length = linear ? (height == 480 ? 38400 : 64000) : 0x4000;
            for (int offset = 0; offset < length; offset++)
            {
                mcga.WriteMemory((linear ? 0xA0000u : 0xB8000u) + (uint)offset, vram[offset]);
            }

            SetMode(mcga, cgaMode, border, index10, extended);
            byte[] actual = Frame(mcga);
            byte[] expected = Reference(vram, cgaMode, border, width, height, linear);

            actual.Should().Equal(expected, $"seed {seed}, mode {cgaMode:X2}");
        }
    }

    private static byte[] Reference(byte[] vram, byte cgaMode, byte border, int width, int height, bool linear)
    {
        byte[] frame = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (linear && width == 320)
                {
                    frame[y * width + x] = vram[y * 320 + x];
                    continue;
                }

                int row = linear ? y * 80 : (y & 1) * 0x2000 + (y >> 1) * 80;
                if (width == 640)
                {
                    int bit = (vram[row + x / 8] >> (7 - x % 8)) & 1;
                    frame[y * width + x] = bit == 0 ? (byte)0 : (cgaMode & 0x04) != 0 ? (byte)7 : (byte)(border & 0x0F);   // TR 1-54: B&W bit picks address 07h
                }
                else
                {
                    int colour = (vram[row + x / 4] >> (6 - 2 * (x % 4))) & 3;
                    int set = (border >> 5) & 1, intensity = (border & 0x10) != 0 ? 8 : 0;
                    frame[y * width + x] = colour == 0 ? (byte)(border & 0x0F) : (byte)(colour * 2 + set + intensity);   // Figure 1-44
                }
            }
        }

        return frame;
    }
}
