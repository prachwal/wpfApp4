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
        mcga.LoadModeTable(11).Should().BeTrue();   // Figures 1-49 and 1-50, mode 11: index 10h = 1Ah, 3D8h = 18h, 3D9h = 3Fh (border colour 0Fh), vertical registers for 480 lines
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
    public void Mode6_AsACgaBiosSetsIt_IsGrey_AndWithTheTableValue18h_UsesTheBorderColour()
    {
        // GLaBIOS (CGA code) sets mode 6 with 3D8h = 1Eh, 3D9h = 3Fh. On the MCGA 3D8h bit 2 is B&W (TR 1-54): foreground = palette address 07h (grey 2Ah),
        // not the border colour 0Fh. The MCGA BIOS value is 18h (Figure 1-49, column 6), which gives the 3D9h colour.
        var mcga = new McgaAdapter();
        SetMode(mcga, 0x1E, 0x3F, 0x18);
        mcga.WriteMemory(0xB8000, 0x80);

        Frame(mcga)[0].Should().Be(0x07);
        mcga.Out(0x3D8, 0x18);
        Frame(mcga)[0].Should().Be(0x0F);
        var palette = new uint[McgaAdapter.DacEntries];
        mcga.CopyDacPaletteTo(palette);
        palette[0x0F].Should().Be(0xFFFFFFFFu);   // Figure 1-51: address 0Fh = 3Fh,3Fh,3Fh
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

    // ---- initialization tables, timing, picture size, vertical retrace interrupt (TR Figures 1-49, 1-50, pages 1-38, 1-46, 1-47, 1-51, 1-71) ----

    [Theory]
    [InlineData(0, 0x28, 0x30, 0x00, 0x18, McgaMode.Text)]            // Figure 1-50 modes 0,1: 3D8h = 28h, 3D9h = 30h, 3DDh = 00h
    [InlineData(1, 0x28, 0x30, 0x00, 0x18, McgaMode.Text)]
    [InlineData(2, 0x29, 0x30, 0x00, 0x18, McgaMode.Text)]            // modes 2,3: 29h
    [InlineData(3, 0x29, 0x30, 0x00, 0x18, McgaMode.Text)]
    [InlineData(4, 0x0A, 0x30, 0x00, 0x18, McgaMode.Cga320x200x4)]    // modes 4,5: 0Ah
    [InlineData(5, 0x0A, 0x30, 0x00, 0x18, McgaMode.Cga320x200x4)]
    [InlineData(6, 0x18, 0x3F, 0x00, 0x18, McgaMode.Cga640x200x2)]    // mode 6: 3D8h = 18h, 3D9h = 3Fh
    [InlineData(11, 0x18, 0x3F, 0x00, 0x1A, McgaMode.Mcga640x480x2)]  // mode 11: index 10h = 1Ah (Figure 1-49)
    [InlineData(13, 0x08, 0x30, 0x04, 0x19, McgaMode.Mcga320x200x256)] // mode 13: 3D8h = 08h, 3DDh = 04h, index 10h = 19h
    public void LoadModeTable_SetsTheRegistersOfFigures_1_49_And_1_50(int mode, byte cga, byte border, byte extended, byte index10, McgaMode expected)
    {
        var mcga = new McgaAdapter();

        mcga.LoadModeTable(mode).Should().BeTrue();

        mcga.ModeControl.Should().Be(cga);
        mcga.BorderControl.Should().Be(border);
        mcga.ExtendedModeControl.Should().Be(extended);
        mcga.Register(0x10).Should().Be(index10);
        mcga.Register(0x11).Should().Be(0x30);
        mcga.PelMask.Should().Be(0xFF);
        mcga.Mode.Should().Be(expected);
    }

    [Fact]
    public void LoadModeTable_RefusesModesWithoutATable()
    {
        new McgaAdapter().LoadModeTable(7).Should().BeFalse();   // the figures list 0-6, 11 and 13
    }

    [Theory]
    // index: 00 01 02 03 04 05 06 07 09 (Figure 1-49) per column
    [InlineData(3, 0x30, 0x27, 0x2A, 0x26, 0xB0, 0x0D, 0x8F, 0x9B, 0x07, 0x46)]
    [InlineData(5, 0x30, 0x27, 0x2A, 0x26, 0xB0, 0x0D, 0x8F, 0x9B, 0x01, 0x46)]
    [InlineData(6, 0x30, 0x27, 0x2A, 0x26, 0xB0, 0x0D, 0x8F, 0x9B, 0x01, 0x46)]
    [InlineData(11, 0x30, 0x27, 0x2A, 0x26, 0xFF, 0x0A, 0xDF, 0xE9, 0x00, 0x04)]
    [InlineData(13, 0x30, 0x27, 0x2A, 0x26, 0xB0, 0x0D, 0x8F, 0x9B, 0x00, 0x46)]
    public void LoadModeTable_SetsTheCrtcRegisters_OfFigure_1_49(int mode, int r0, int r1, int r2, int r3, int r4, int r5, int r6, int r7, int r9, int r12)
    {
        var mcga = new McgaAdapter();
        mcga.LoadModeTable(mode);

        int[] expected = [r0, r1, r2, r3, r4, r5, r6, r7];
        for (int index = 0; index < expected.Length; index++) mcga.Register(index).Should().Be((byte)expected[index], $"index {index:X2}h");
        mcga.Register(0x09).Should().Be((byte)r9);
        mcga.Register(0x12).Should().Be((byte)r12);   // 46h = positive vertical sync (400 lines), 04h = negative (480 lines): TR 1-38, 1-51
    }

    [Fact]
    public void Reset_LoadsTheTableOfModes2And3()
    {
        var mcga = new McgaAdapter();
        mcga.Out(0x3D4, 0x04); mcga.Out(0x3D5, 0x11);
        mcga.LoadModeTable(11);
        mcga.Reset();

        // TR 1-46: index 01h = 27h after reset; the other values are the BIOS state of Figure 1-49 / 1-50 modes 2,3.
        mcga.Register(0x01).Should().Be(0x27);
        mcga.Register(0x04).Should().Be(0xB0);
        mcga.Register(0x10).Should().Be(0x18);
        mcga.ModeControl.Should().Be(0x29);
        mcga.BorderControl.Should().Be(0x30);
        mcga.PelMask.Should().Be(0xFF);
        mcga.Mode.Should().Be(McgaMode.Text);
        mcga.PictureHeight.Should().Be(400);
    }

    [Theory]
    [InlineData(3, 400, 449, 412, 414)]    // 400-line tables: displayed 8Fh + 100h + 1 = 400; total 1B0h + 0Dh + 4 = 449; sync 9Bh + 100h + 1 = 412, 2 lines wide (index 03h = 26h)
    [InlineData(13, 400, 449, 412, 414)]
    [InlineData(11, 480, 525, 490, 492)]   // mode 11: DFh -> 480, FFh + 100h + 0Ah + 4 = 525 ("525 for 60 Hz", TR 1-47), E9h -> 490
    public void Timing_FromTheTables_GivesTheLineCounts_OfTheMonitorModes(int mode, int visible, int total, int syncStart, int syncEnd)
    {
        var mcga = new McgaAdapter();
        mcga.LoadModeTable(mode);

        mcga.TimingFromRegisters.Should().BeTrue();
        McgaTiming timing = mcga.Timing;
        timing.VisibleLines.Should().Be(visible);
        timing.TotalLines.Should().Be(total);
        timing.VsyncStart.Should().Be(syncStart);
        timing.VsyncEnd.Should().Be(syncEnd);
        timing.LineDots.Should().Be(800);                   // (30h + 2) x 16 dot clocks at 25.175 MHz
        timing.DisplayDots.Should().Be(640);                // (27h + 1) x 16
        timing.LineFrequency.Should().BeApproximately(31_500, 100);   // TR 1-38: "31.5 kHz analog ... display"
        mcga.PictureHeight.Should().Be(visible);
        mcga.ScanLines.Should().Be(visible);
        mcga.PictureWidth.Should().Be(640);
    }

    [Fact]
    public void Timing_FrameRates_AreTheOnesOfTheMonitor()
    {
        var mcga = new McgaAdapter();
        mcga.Timing.FrameFrequency.Should().BeApproximately(70.08, 0.05);   // 400 lines
        mcga.FrameClocks.Should().BeCloseTo(PcMachine.ClockHz * 449L * 800 / McgaAdapter.DotClockHz, 2);
        mcga.LoadModeTable(11);
        mcga.Timing.FrameFrequency.Should().BeApproximately(59.94, 0.05);   // 480 lines, "525 for 60 Hz"
        mcga.FrameClocks.Should().BeCloseTo(PcMachine.ClockHz * 525L * 800 / McgaAdapter.DotClockHz, 2);
    }

    [Fact]
    public void VerticalRegisters_ChangeTheNumberOfLines_AndTheSizeOfThePicture()
    {
        var mcga = new McgaAdapter();
        // A program (or BIOS) that loads the 480-line values by hand into a text mode: vertical displayed DFh (+ ninth bit), total FFh + 0Ah, sync E9h, negative sync.
        foreach ((int index, int value) in new[] { (0x04, 0xFF), (0x05, 0x0A), (0x06, 0xDF), (0x07, 0xE9), (0x12, 0x04) })
        {
            mcga.Out(0x3D4, (byte)index); mcga.Out(0x3D5, (byte)value);
        }

        mcga.Mode.Should().Be(McgaMode.Text);
        mcga.TimingFromRegisters.Should().BeTrue();
        mcga.Timing.TotalLines.Should().Be(525);
        mcga.PictureHeight.Should().Be(480);   // the picture follows the registers, not the mode
    }

    [Fact]
    public void Timing_ThatTheMonitorCannotLockTo_KeepsTheStandardTimingOfTheMode()
    {
        var mcga = new McgaAdapter();
        // The 6845 values of a CGA BIOS for 80x25 text: 71h total, 50h displayed, 1Fh/06h vertical total/adjust, 19h rows, 1Ch sync. 113+2 characters = 13.7 kHz.
        foreach ((int index, int value) in new[] { (0x00, 0x71), (0x01, 0x50), (0x02, 0x5A), (0x03, 0x0F), (0x04, 0x1F), (0x05, 0x06), (0x06, 0x19), (0x07, 0x1C) })
        {
            mcga.Out(0x3D4, (byte)index); mcga.Out(0x3D5, (byte)value);
        }

        mcga.TimingFromRegisters.Should().BeFalse();
        mcga.PictureHeight.Should().Be(400);
        mcga.Timing.TotalLines.Should().Be(449);
        // Mode 11 selected with such registers still gets the 480-line standard timing.
        mcga.Out(0x3D4, 0x10); mcga.Out(0x3D5, 0x1A);
        mcga.PictureHeight.Should().Be(480);
        mcga.Timing.TotalLines.Should().Be(525);
    }

    [Fact]
    public void InhibitWrite_KeepsTheTimingRegisters_ButNotTheOthers()
    {
        var mcga = new McgaAdapter();
        mcga.Out(0x3D4, 0x10); mcga.Out(0x3D5, 0x98);   // TR 1-49 bit 7: "prevents any writes to the horizontal and vertical registers"
        mcga.Out(0x3D4, 0x04); mcga.Out(0x3D5, 0x11);
        mcga.Out(0x3D4, 0x07); mcga.Out(0x3D5, 0x11);
        mcga.Out(0x3D4, 0x0C); mcga.Out(0x3D5, 0x12);   // start of screen is not a horizontal/vertical register

        mcga.Register(0x04).Should().Be(0xB0);
        mcga.Register(0x07).Should().Be(0x9B);
        mcga.Register(0x0C).Should().Be(0x12);
        mcga.Timing.TotalLines.Should().Be(449);
    }

    /// <summary>Advances a fresh adapter to the beam position of <paramref name="line"/>, <paramref name="dot"/> dots into it (the adapter clock starts at 0).</summary>
    private static McgaAdapter AtBeam(int mode, int line, int dot)
    {
        var mcga = new McgaAdapter();
        mcga.LoadModeTable(mode);
        McgaTiming timing = mcga.Timing;
        mcga.Advance(((long)line * timing.LineDots + dot) * mcga.FrameClocks / timing.FrameDots + 1);
        return mcga;
    }

    [Theory]
    [InlineData(3, 410, 0x01)]   // below the 400 displayed lines: -display enable = 1 (blanked); no vertical sync yet
    [InlineData(3, 411, 0x01)]
    [InlineData(3, 412, 0x09)]   // vertical sync at lines 412-413 (start 9Bh + 1, width 2)
    [InlineData(3, 413, 0x09)]
    [InlineData(3, 414, 0x01)]
    [InlineData(11, 489, 0x01)]
    [InlineData(11, 490, 0x09)]  // mode 11: E9h + 100h + 1 = 490
    [InlineData(11, 491, 0x09)]
    [InlineData(11, 492, 0x01)]
    public void Status_VerticalSync_FollowsTheVerticalRegisters(int mode, int line, int expected)
    {
        AtBeam(mode, line, 10).In(0x3DA).Should().Be((byte)expected);   // TR 1-56, Figure 1-45: bit 3 = vertical sync, bit 0 = -display enable
    }

    [Theory]
    [InlineData(3, 100, 10, 0x00)]    // inside the 640 displayed dots of a displayed line: display enabled
    [InlineData(3, 100, 620, 0x00)]
    [InlineData(3, 100, 660, 0x01)]   // (27h + 1) x 16 = 640 dots displayed, then horizontal blanking (one 4.77 MHz clock is 5.3 dots, so the dots are not on the edge)
    [InlineData(3, 399, 10, 0x00)]
    [InlineData(3, 400, 10, 0x01)]    // line 400 is the first below the displayed lines
    [InlineData(11, 479, 10, 0x00)]
    [InlineData(11, 480, 10, 0x01)]   // mode 11: 480 displayed lines
    public void Status_DisplayEnable_FollowsTheDisplayedLinesAndCharacters(int mode, int line, int dot, int expected)
    {
        AtBeam(mode, line, dot).In(0x3DA).Should().Be((byte)expected);
    }

    [Fact]
    public void Status_VerticalSyncRepeatsOncePerFrame()
    {
        var mcga = new McgaAdapter();
        mcga.LoadModeTable(11);
        long step = mcga.FrameClocks / 5250;     // about a tenth of a line
        int risingEdges = 0;
        bool previous = false;
        for (long clock = 0; clock < mcga.FrameClocks * 3; clock += step)
        {
            mcga.Advance(step);
            bool vsync = (mcga.In(0x3DA) & 0x08) != 0;
            if (vsync && !previous) risingEdges++;
            previous = vsync;
        }

        risingEdges.Should().BeInRange(2, 3);   // three frames of 525 lines
    }

    [Fact]
    public void Status_DisplayDisabled_BlanksTheWholeFrame()
    {
        var mcga = AtBeam(3, 100, 10);
        mcga.Out(0x3D8, 0x21);   // 3D8h bit 3 clear: no video

        mcga.In(0x3DA).Should().Be(0x01);
    }

    private static void IrqControl(McgaAdapter mcga, byte value) { mcga.Out(0x3D4, 0x11); mcga.Out(0x3D5, value); }

    [Fact]
    public void VerticalRetraceInterrupt_FiresAtTheEndOfTheDisplayedLines_WhenEnabledAsInTheTr()
    {
        int interrupts = 0;
        var mcga = new McgaAdapter(() => interrupts++);
        // TR 1-71: "1. Clear bit 4 to clear the interrupt latch. 2. Clear bit 5 to enable the interrupt. 3. Set bit 4 to enable the latch."
        IrqControl(mcga, 0x00);
        IrqControl(mcga, 0x10);
        long retrace = 400L * mcga.FrameClocks / 449;

        mcga.Advance(retrace - 20);
        interrupts.Should().Be(0);
        (mcga.In(0x3DA) & 0x08).Should().Be(0);
        mcga.Advance(40);
        interrupts.Should().Be(1);
        mcga.Out(0x3D4, 0x11);
        (mcga.In(0x3D5) & 0x40).Should().Be(0x40);   // TR 1-51 bit 6: the memory controller is causing an interrupt

        mcga.Advance(mcga.FrameClocks);              // the latch is still set: no second interrupt before software clears it
        interrupts.Should().Be(1);

        IrqControl(mcga, 0x00);                      // clear the latch
        mcga.Out(0x3D4, 0x11);
        (mcga.In(0x3D5) & 0x40).Should().Be(0);
        IrqControl(mcga, 0x10);
        mcga.Advance(mcga.FrameClocks);
        interrupts.Should().Be(2);
    }

    [Fact]
    public void VerticalRetraceInterrupt_DoesNotFire_WhenDisabledOrHeldClear()
    {
        int interrupts = 0;
        var mcga = new McgaAdapter(() => interrupts++);
        // Reset value 30h: bit 5 = 1 (IRQ2 disabled), bit 4 = 1 (latch not held clear): the latch sets, the status bit stays 0, no interrupt.
        mcga.Advance(mcga.FrameClocks * 2);
        interrupts.Should().Be(0);
        mcga.IrqLatch.Should().BeTrue();
        mcga.Out(0x3D4, 0x11);
        (mcga.In(0x3D5) & 0x40).Should().Be(0);

        IrqControl(mcga, 0x00);                      // bit 4 = 0: the latch is held clear, even with the interrupt enabled
        mcga.Advance(mcga.FrameClocks * 2);
        interrupts.Should().Be(0);
        mcga.IrqLatch.Should().BeFalse();
    }

    [Fact]
    public void Bus_WiresTheRetraceInterruptToIrq2()
    {
        PcBus.McgaIrq.Should().Be(2);   // TR 1-71: "The vertical retrace interrupt is on IRQ2"
    }

    [Fact]
    public void Modes4And5_IgnoreTheBwBit()
    {
        var mcga = new McgaAdapter();
        mcga.LoadModeTable(4);
        mcga.WriteMemory(0xB8000, 0b01_10_11_00);
        byte[] colour = Frame(mcga);
        mcga.Out(0x3D8, 0x0E);   // 3D8h bit 2 (B&W) set: TR 1-54 gives it a meaning only "in modes 6 and 11"; Figure 1-50 lists 0Ah for modes 4,5

        Frame(mcga).Should().Equal(colour);
    }
}
