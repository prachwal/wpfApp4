using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

/// <summary>
/// PPU background rendering, scroll registers, $2007 access and palette.
/// Reference: nesdev wiki "PPU scrolling", "PPU registers", "PPU rendering", "PPU palettes".
/// </summary>
public sealed class PpuBackgroundTests
{
    private static INesMapper CreateMapper(NesMirroring mirroring = NesMirroring.Horizontal) => NesMapperFactory.Create(
        new NesCartridge(0, 0, new byte[16 * 1024], [], 0, 0, 8 * 1024, 0, mirroring, false, false, 0, 0));

    /// <summary>A PPU past its warm-up (register writes are accepted) in the middle of frame 0, rendering off.</summary>
    private static Ppu2C02 Create(NesMirroring mirroring = NesMirroring.Horizontal)
    {
        var timing = NesRegionTiming.Ntsc;
        var ppu = new Ppu2C02(timing, CreateMapper(mirroring));
        ppu.RunTo(((long)timing.WarmupCpuCycles * timing.CpuDivisor) + 100);
        return ppu;
    }

    private static void SetAddress(Ppu2C02 ppu, int address)
    {
        ppu.WriteRegister(6, (byte)(address >> 8));
        ppu.WriteRegister(6, (byte)address);
    }

    private static void WriteVram(Ppu2C02 ppu, int address, params byte[] data)
    {
        SetAddress(ppu, address);
        foreach (var b in data)
        {
            ppu.WriteRegister(7, b);
        }
    }

    private static void RunFrames(Ppu2C02 ppu, int frames)
    {
        long target = ppu.FrameCount + frames;
        while (ppu.FrameCount < target)
        {
            ppu.RunTo(ppu.Clock + 400);
        }
    }

    /// <summary>Tile 0 = one pixel column (bit 7 of the low plane) in every row; every nametable entry is tile 0.</summary>
    private static Ppu2C02 CreateWithColumnTile()
    {
        var ppu = Create();
        WriteVram(ppu, 0x0000, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0, 0, 0, 0, 0, 0, 0, 0);
        WriteVram(ppu, 0x3F00, 0x0F, 0x30);
        return ppu;
    }

    private static void EnableBackground(Ppu2C02 ppu, byte mask = 0x0A)
    {
        SetAddress(ppu, 0); // t = v = 0, write toggle clear
        ppu.WriteRegister(5, 0);
        ppu.WriteRegister(5, 0);
        ppu.WriteRegister(1, mask);
        RunFrames(ppu, 2);
    }

    [Fact]
    public void Write_2006_Twice_Sets_V_And_Toggles_W()
    {
        var ppu = Create();

        ppu.WriteRegister(6, 0x21);
        Assert.True(ppu.WriteToggle);
        Assert.Equal(0x2100, ppu.TempAddress); // t = (value & $3F) << 8; v is not touched by the first write
        Assert.Equal(0, ppu.VramAddress);

        ppu.WriteRegister(6, 0x08);
        Assert.False(ppu.WriteToggle);
        Assert.Equal(0x2108, ppu.VramAddress);
        Assert.Equal(0x2108, ppu.TempAddress);
    }

    [Fact]
    public void Write_2006_First_Write_Clears_Bit_14_Of_T()
    {
        var ppu = Create();

        ppu.WriteRegister(6, 0xFF);
        ppu.WriteRegister(6, 0xFF);

        Assert.Equal(0x3FFF, ppu.VramAddress);
    }

    [Fact]
    public void Read_2002_Resets_Write_Toggle()
    {
        var ppu = Create();
        ppu.WriteRegister(6, 0x21);

        ppu.ReadRegister(2);

        Assert.False(ppu.WriteToggle);
    }

    [Fact]
    public void Write_2005_Sets_Fine_X_And_Coarse_X_In_T()
    {
        var ppu = Create();

        ppu.WriteRegister(5, 0x7D); // 0111 1101: coarse X = 01111 = 15, fine X = 101 = 5
        Assert.Equal(5, ppu.FineX);
        Assert.Equal(15, ppu.TempAddress & 0x1F);
        Assert.True(ppu.WriteToggle);

        ppu.WriteRegister(5, 0x5E); // 0101 1110: coarse Y = 01011 = 11, fine Y = 110 = 6
        Assert.Equal((6 << 12) | (11 << 5) | 15, ppu.TempAddress);
        Assert.False(ppu.WriteToggle);
    }

    [Fact]
    public void Write_2000_Sets_Nametable_Select_In_T()
    {
        var ppu = Create();

        ppu.WriteRegister(0, 0x03);

        Assert.Equal(0x0C00, ppu.TempAddress & 0x0C00);
    }

    [Fact]
    public void Read_2007_Below_3F00_Is_Buffered_One_Read_Late()
    {
        var ppu = Create();
        WriteVram(ppu, 0x2000, 0x11, 0x22);
        SetAddress(ppu, 0x2000);

        byte first = ppu.ReadRegister(7);
        byte second = ppu.ReadRegister(7);
        byte third = ppu.ReadRegister(7);

        Assert.Equal(0x00, first); // the buffer was empty
        Assert.Equal(0x11, second);
        Assert.Equal(0x22, third);
        Assert.Equal(0x2003, ppu.VramAddress);
    }

    [Fact]
    public void Read_2007_Palette_Is_Immediate_And_Buffer_Loads_Nametable_Under_It()
    {
        var ppu = Create();
        WriteVram(ppu, 0x2F00, 0x77); // the nametable byte "under" $3F00
        WriteVram(ppu, 0x3F00, 0x21);
        SetAddress(ppu, 0x3F00);

        byte palette = ppu.ReadRegister(7);
        SetAddress(ppu, 0x2000);
        byte buffered = ppu.ReadRegister(7); // returns what the palette read left in the buffer

        Assert.Equal(0x21, palette & 0x3F);
        Assert.Equal(0x77, buffered);
    }

    [Fact]
    public void Read_2007_Palette_Bits_7_And_6_Come_From_The_Open_Bus_Latch()
    {
        var ppu = Create();
        WriteVram(ppu, 0x3F00, 0x21);
        SetAddress(ppu, 0x3F00);
        ppu.WriteRegister(1, 0x00); // the write drives the latch to $00
        ppu.WriteRegister(2, 0xC0); // write to a read-only register still drives the latch ($2002 write is ignored)

        byte palette = ppu.ReadRegister(7);

        Assert.Equal(0xC0, palette & 0xC0);
        Assert.Equal(0x21, palette & 0x3F);
    }

    [Fact]
    public void Palette_Mirrors_3F10_To_3F00()
    {
        var ppu = Create();

        WriteVram(ppu, 0x3F10, 0x15);
        SetAddress(ppu, 0x3F00);
        Assert.Equal(0x15, ppu.ReadRegister(7) & 0x3F);

        WriteVram(ppu, 0x3F04, 0x16);
        SetAddress(ppu, 0x3F14);
        Assert.Equal(0x16, ppu.ReadRegister(7) & 0x3F);

        WriteVram(ppu, 0x3F18, 0x17);
        SetAddress(ppu, 0x3F08);
        Assert.Equal(0x17, ppu.ReadRegister(7) & 0x3F);

        WriteVram(ppu, 0x3F0C, 0x18);
        SetAddress(ppu, 0x3F1C);
        Assert.Equal(0x18, ppu.ReadRegister(7) & 0x3F);
    }

    [Fact]
    public void Palette_Entry_3F11_Is_Not_Mirrored()
    {
        var ppu = Create();
        WriteVram(ppu, 0x3F01, 0x11);
        WriteVram(ppu, 0x3F11, 0x22);

        SetAddress(ppu, 0x3F01);

        Assert.Equal(0x11, ppu.ReadRegister(7) & 0x3F);
    }

    [Fact]
    public void Palette_Is_Mirrored_Every_32_Bytes_Within_3F00_3FFF()
    {
        var ppu = Create();
        WriteVram(ppu, 0x3F00, 0x12);
        WriteVram(ppu, 0x3FE0, 0x34);

        SetAddress(ppu, 0x3F00);

        Assert.Equal(0x34, ppu.ReadRegister(7) & 0x3F);
    }

    [Fact]
    public void Palette_Stores_Only_Six_Bits()
    {
        var ppu = Create();
        WriteVram(ppu, 0x3F02, 0xFF);

        SetAddress(ppu, 0x3F02);

        Assert.Equal(0x3F, ppu.ReadRegister(7) & 0x3F);
        SetAddress(ppu, 0x3F02);
        ppu.WriteRegister(1, 0x00);
        Assert.Equal(0x00, ppu.ReadRegister(7) & 0xC0); // the stored byte has no bits 7-6; they come from the latch
    }

    [Fact]
    public void Greyscale_Masks_Palette_Reads_To_30()
    {
        var ppu = Create();
        WriteVram(ppu, 0x3F00, 0x16);
        ppu.WriteRegister(1, 0x01);
        SetAddress(ppu, 0x3F00);

        Assert.Equal(0x10, ppu.ReadRegister(7) & 0x3F);
    }

    [Fact]
    public void Increment_32_When_2000_Bit2_Set()
    {
        var ppu = Create();
        ppu.WriteRegister(0, 0x04);
        SetAddress(ppu, 0x2000);

        ppu.WriteRegister(7, 0x01);

        Assert.Equal(0x2020, ppu.VramAddress);
    }

    [Fact]
    public void Increment_1_When_2000_Bit2_Clear()
    {
        var ppu = Create();
        SetAddress(ppu, 0x2000);

        ppu.WriteRegister(7, 0x01);
        ppu.ReadRegister(7);

        Assert.Equal(0x2002, ppu.VramAddress);
    }

    [Fact]
    public void Vram_Address_Is_15_Bits_And_Memory_Sees_The_Low_14()
    {
        var ppu = Create();
        SetAddress(ppu, 0x3FFF);

        ppu.WriteRegister(7, 0x01);

        // v is a 15-bit counter ($4000 after $3FFF); the PPU memory map repeats every $4000, so bit 14 is not seen.
        Assert.Equal(0x4000, ppu.VramAddress);
        Assert.Equal(0x0000, ppu.VramAddress & 0x3FFF);
    }

    [Fact]
    public void ChrRam_Writable_Via_2007()
    {
        var ppu = Create();
        WriteVram(ppu, 0x0123, 0xAB);

        SetAddress(ppu, 0x0123);
        ppu.ReadRegister(7); // buffered: first read returns the old buffer

        Assert.Equal(0xAB, ppu.ReadRegister(7));
        Assert.Equal(0xAB, ppu.Mapper.PpuRead(0x0123));
    }

    [Fact]
    public void Nametable_Mirroring_Comes_From_The_Mapper()
    {
        var vertical = Create(NesMirroring.Vertical);
        WriteVram(vertical, 0x2000, 0x5A);
        SetAddress(vertical, 0x2800);
        vertical.ReadRegister(7);
        Assert.Equal(0x5A, vertical.ReadRegister(7)); // vertical: $2000 and $2800 are the same table

        var horizontal = Create(NesMirroring.Horizontal);
        WriteVram(horizontal, 0x2000, 0x5A);
        SetAddress(horizontal, 0x2400);
        horizontal.ReadRegister(7);
        Assert.Equal(0x5A, horizontal.ReadRegister(7)); // horizontal: $2000 and $2400 are the same table
    }

    [Fact]
    public void Palette_Has_64_Entries_With_0F_Black_And_30_White()
    {
        Assert.Equal(64, NesPalette.Ntsc.Length);
        Assert.Equal(0xFF000000u, NesPalette.Ntsc[0x0F]);
        Assert.Equal(0xFFFFFFFFu, NesPalette.Ntsc[0x20]);
        uint white = NesPalette.Ntsc[0x30];
        Assert.Equal(0xFFu, white >> 24);
        Assert.True(((white >> 16) & 0xFF) >= 0xF0);
        Assert.True(((white >> 8) & 0xFF) >= 0xF0);
        Assert.True((white & 0xFF) >= 0xF0);
    }

    [Fact]
    public void Frame_Is_256_By_240()
    {
        Assert.Equal(256 * 240, Create().Frame.Length);
    }

    [Fact]
    public void Background_Pixel_Color_Comes_From_Palette_Index()
    {
        var ppu = Create();
        WriteVram(ppu, 0x0000, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0); // tile 0: every pixel is colour 1
        WriteVram(ppu, 0x3F00, 0x0F, 0x30);
        EnableBackground(ppu);

        Assert.Equal(NesPalette.Ntsc[0x30], ppu.Frame[0]);
        Assert.Equal(NesPalette.Ntsc[0x30], ppu.Frame[(100 * 256) + 100]);
        Assert.Equal(NesPalette.Ntsc[0x30], ppu.Frame[(239 * 256) + 255]);
    }

    [Fact]
    public void Transparent_Background_Pixel_Shows_The_Backdrop()
    {
        var ppu = Create();
        WriteVram(ppu, 0x3F00, 0x21, 0x30); // tile 0 is blank: colour 0
        EnableBackground(ppu);

        Assert.Equal(NesPalette.Ntsc[0x21], ppu.Frame[0]);
        Assert.Equal(NesPalette.Ntsc[0x21], ppu.Frame[(120 * 256) + 128]);
    }

    [Fact]
    public void Left_Eight_Pixels_Are_Hidden_Without_Mask_Bit_1()
    {
        var ppu = Create();
        WriteVram(ppu, 0x0000, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0);
        WriteVram(ppu, 0x3F00, 0x0F, 0x30);
        EnableBackground(ppu, 0x08);

        Assert.Equal(NesPalette.Ntsc[0x0F], ppu.Frame[7]);
        Assert.Equal(NesPalette.Ntsc[0x30], ppu.Frame[8]);
    }

    [Fact]
    public void Rendering_Off_Shows_The_Backdrop_Colour()
    {
        var ppu = Create();
        WriteVram(ppu, 0x3F00, 0x16);
        SetAddress(ppu, 0x0000);
        RunFrames(ppu, 2);

        Assert.Equal(NesPalette.Ntsc[0x16], ppu.Frame[(50 * 256) + 50]);
    }

    [Fact]
    public void Attribute_Table_Selects_The_Background_Palette()
    {
        var ppu = Create();
        WriteVram(ppu, 0x0000, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0);
        WriteVram(ppu, 0x3F00, 0x0F, 0x01, 0x02, 0x03, 0x0F, 0x11, 0x12, 0x13, 0x0F, 0x21, 0x22, 0x23, 0x0F, 0x31, 0x32, 0x33);
        // Attribute byte of the top-left 32x32 pixels: quadrants 0..3 = palette 0, 1, 2, 3 (bits 1-0, 3-2, 5-4, 7-6).
        WriteVram(ppu, 0x23C0, 0b11_10_01_00);
        EnableBackground(ppu);

        Assert.Equal(NesPalette.Ntsc[0x01], ppu.Frame[(0 * 256) + 0]);   // top-left quadrant: palette 0
        Assert.Equal(NesPalette.Ntsc[0x11], ppu.Frame[(0 * 256) + 16]);  // top-right: palette 1
        Assert.Equal(NesPalette.Ntsc[0x21], ppu.Frame[(16 * 256) + 0]);  // bottom-left: palette 2
        Assert.Equal(NesPalette.Ntsc[0x31], ppu.Frame[(16 * 256) + 16]); // bottom-right: palette 3
    }

    [Fact]
    public void Fine_X_Scroll_Shifts_Output()
    {
        var ppu = CreateWithColumnTile();
        SetAddress(ppu, 0);
        ppu.WriteRegister(5, 0x03); // fine X = 3
        ppu.WriteRegister(5, 0x00);
        ppu.WriteRegister(1, 0x0A);
        RunFrames(ppu, 2);

        // Without scroll the lit column is x = 0, 8, 16 ...; three pixels of fine scroll move it to 5, 13, 21 ...
        uint black = NesPalette.Ntsc[0x0F];
        uint white = NesPalette.Ntsc[0x30];
        for (int x = 0; x < 5; x++)
        {
            Assert.Equal(black, ppu.Frame[x]);
        }

        Assert.Equal(white, ppu.Frame[5]);
        Assert.Equal(black, ppu.Frame[6]);
        Assert.Equal(white, ppu.Frame[13]);
        Assert.Equal(white, ppu.Frame[21]);
    }

    [Fact]
    public void Coarse_X_Scroll_Moves_Whole_Tiles_And_Wraps_Into_The_Next_Nametable()
    {
        var ppu = CreateWithColumnTile();
        // Tile 1 is solid, everything else tile 0 (a lit column per tile). Put tile 1 at the second nametable column 0.
        WriteVram(ppu, 0x0010, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0);
        WriteVram(ppu, 0x2400, 1);
        SetAddress(ppu, 0);
        ppu.WriteRegister(5, 31 << 3); // coarse X = 31: the first tile on screen is the last of table 0, the second is $2400
        ppu.WriteRegister(5, 0);
        ppu.WriteRegister(1, 0x0A);
        RunFrames(ppu, 2);

        uint white = NesPalette.Ntsc[0x30];
        Assert.Equal(white, ppu.Frame[0]);  // tile 0 of table 0: lit column at its left edge
        Assert.Equal(white, ppu.Frame[8]);  // tile 1 of table 1: solid
        Assert.Equal(white, ppu.Frame[15]);
        Assert.Equal(NesPalette.Ntsc[0x0F], ppu.Frame[7]);
    }

    [Fact]
    public void Fine_Y_Scroll_Moves_Rows_Up()
    {
        var ppu = Create();
        // Tile 0: only row 3 has pixels. Fine Y = 3 puts that row on scanline 0.
        WriteVram(ppu, 0x0000, 0, 0, 0, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        WriteVram(ppu, 0x3F00, 0x0F, 0x30);
        SetAddress(ppu, 0);
        ppu.WriteRegister(5, 0x00);
        ppu.WriteRegister(5, 0x03); // fine Y = 3
        ppu.WriteRegister(1, 0x0A);
        RunFrames(ppu, 2);

        uint white = NesPalette.Ntsc[0x30];
        Assert.Equal(white, ppu.Frame[0]);
        Assert.Equal(NesPalette.Ntsc[0x0F], ppu.Frame[1 * 256]);
        Assert.Equal(white, ppu.Frame[8 * 256]);
    }

    [Fact]
    public void Pattern_Table_Select_In_2000_Bit4_Picks_The_Background_Pattern_Table()
    {
        var ppu = Create();
        WriteVram(ppu, 0x1000, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0);
        WriteVram(ppu, 0x3F00, 0x0F, 0x30);
        ppu.WriteRegister(0, 0x10);
        EnableBackground(ppu);

        Assert.Equal(NesPalette.Ntsc[0x30], ppu.Frame[0]);
    }

    [Fact]
    public void Vertical_Copy_Reloads_V_From_T_On_Prerender_Dots_280_To_304()
    {
        var ppu = CreateWithColumnTile();
        // t = $2D75: fine Y 2, nametable 3, coarse Y 11, coarse X 21 (every field non-zero).
        EnableRenderingWithT(ppu, 0x2D75);

        RunToLine(ppu, 261, 279);
        Assert.NotEqual(0x2D75 & 0x7BE0, ppu.VramAddress & 0x7BE0); // a frame of Y increments has moved them away from t
        RunToLine(ppu, 261, 280);
        Assert.Equal(0x2D75 & 0x7BE0, ppu.VramAddress & 0x7BE0);
        RunToLine(ppu, 261, 304);
        Assert.Equal(0x2D75 & 0x7BE0, ppu.VramAddress & 0x7BE0);
    }

    [Fact]
    public void Horizontal_Copy_Reloads_V_From_T_On_Dot_257()
    {
        var ppu = CreateWithColumnTile();
        EnableRenderingWithT(ppu, 0x2D75);

        RunToLine(ppu, 10, 256);
        Assert.NotEqual(0x2D75 & 0x041F, ppu.VramAddress & 0x041F); // 34 coarse X steps have moved it
        RunToLine(ppu, 10, 257);
        Assert.Equal(0x2D75 & 0x041F, ppu.VramAddress & 0x041F);
    }

    [Fact]
    public void Coarse_Y_29_With_Fine_Y_7_Wraps_To_0_And_Toggles_Nametable_Bit_11()
    {
        var ppu = CreateWithColumnTile();
        EnableRenderingWithScroll(ppu, 0x00, (29 << 3) | 7);

        RunToLine(ppu, 0, 255);
        Assert.Equal(29, (ppu.VramAddress >> 5) & 0x1F);
        Assert.Equal(7, (ppu.VramAddress >> 12) & 7);
        Assert.Equal(0, ppu.VramAddress & 0x0800);
        RunToLine(ppu, 0, 256);

        Assert.Equal(0, (ppu.VramAddress >> 5) & 0x1F);
        Assert.Equal(0, (ppu.VramAddress >> 12) & 7);
        Assert.Equal(0x0800, ppu.VramAddress & 0x0800);
    }

    [Fact]
    public void Coarse_Y_31_Wraps_To_0_Without_Toggling_The_Nametable()
    {
        var ppu = CreateWithColumnTile();
        EnableRenderingWithScroll(ppu, 0x00, (31 << 3) | 7);

        RunToLine(ppu, 0, 255);
        Assert.Equal(31, (ppu.VramAddress >> 5) & 0x1F);
        RunToLine(ppu, 0, 256);

        Assert.Equal(0, (ppu.VramAddress >> 5) & 0x1F);
        Assert.Equal(0, (ppu.VramAddress >> 12) & 7);
        Assert.Equal(0, ppu.VramAddress & 0x0800); // rows 30 and 31 are the attribute area: no flip
    }

    [Fact]
    public void Coarse_Y_Below_29_Increments_Without_Touching_The_Nametable()
    {
        var ppu = CreateWithColumnTile();
        EnableRenderingWithScroll(ppu, 0x00, (5 << 3) | 7);

        RunToLine(ppu, 0, 256);

        Assert.Equal(6, (ppu.VramAddress >> 5) & 0x1F);
        Assert.Equal(0, (ppu.VramAddress >> 12) & 7);
        Assert.Equal(0, ppu.VramAddress & 0x0800);
    }

    [Fact]
    public void Coarse_X_31_Wraps_To_0_And_Toggles_Nametable_Bit_10_At_Dot_8()
    {
        var ppu = CreateWithColumnTile();
        // Coarse X 29: the two prefetched tiles (dots 328 and 336) leave 31, the increment at dot 8 wraps.
        EnableRenderingWithScroll(ppu, 29 << 3, 0x00);

        RunToLine(ppu, 0, 7);
        Assert.Equal(31, ppu.VramAddress & 0x1F);
        Assert.Equal(0, ppu.VramAddress & 0x0400);
        RunToLine(ppu, 0, 8);

        Assert.Equal(0, ppu.VramAddress & 0x1F);
        Assert.Equal(0x0400, ppu.VramAddress & 0x0400);
    }

    [Fact]
    public void Coarse_X_Wrap_Also_Happens_At_Dot_328_Of_The_Prerender_Line()
    {
        var ppu = CreateWithColumnTile();
        EnableRenderingWithScroll(ppu, 31 << 3, 0x00);

        RunToLine(ppu, 261, 327);
        Assert.Equal(31, ppu.VramAddress & 0x1F);
        Assert.Equal(0, ppu.VramAddress & 0x0400);
        RunToLine(ppu, 261, 328);

        Assert.Equal(0, ppu.VramAddress & 0x1F);
        Assert.Equal(0x0400, ppu.VramAddress & 0x0400);
    }

    [Fact]
    public void Rendering_Increments_V_Y_At_Dot_256_And_Copies_X_At_Dot_257()
    {
        var ppu = CreateWithColumnTile();
        EnableBackgroundOnly(ppu);
        RunToLine(ppu, 10, 255);
        int before = ppu.VramAddress;
        Assert.Equal(10 & 7, (before >> 12) & 7); // fine Y follows the scanline
        RunToLine(ppu, 10, 256);
        Assert.Equal(11 & 7, (ppu.VramAddress >> 12) & 7); // dot 256 increments Y
        RunToLine(ppu, 10, 257);
        Assert.Equal(0, ppu.VramAddress & 0x041F); // t = 0: the horizontal bits come back to 0
    }

    [Fact]
    public void Read_2007_During_Rendering_Increments_Coarse_X_And_Y_Together()
    {
        var ppu = CreateWithColumnTile();
        EnableBackgroundOnly(ppu);
        RunToLine(ppu, 20, 100);
        int before = ppu.VramAddress;

        ppu.ReadRegister(7);

        // Not +1: both counters step (nesdev "PPU scrolling#$2007 reads and writes").
        Assert.Equal(((before >> 12) & 7) + 1, (ppu.VramAddress >> 12) & 7);
        Assert.Equal(((before & 0x1F) + 1) & 0x1F, ppu.VramAddress & 0x1F);
    }

    [Fact]
    public void Reading_2004_Masks_The_Unused_Attribute_Bits()
    {
        var ppu = Create();
        ppu.WriteRegister(3, 2);
        ppu.WriteRegister(4, 0xFF);

        ppu.WriteRegister(3, 2);

        Assert.Equal(0xE3, ppu.ReadRegister(4));
    }

    [Fact]
    public void Emphasis_Attenuates_The_Other_Colours()
    {
        var plain = Create();
        WriteVram(plain, 0x3F00, 0x30);
        SetAddress(plain, 0);
        RunFrames(plain, 2);
        uint white = plain.Frame[0];

        var emphasised = Create();
        WriteVram(emphasised, 0x3F00, 0x30);
        SetAddress(emphasised, 0);
        emphasised.WriteRegister(1, 0x20); // bit 5: emphasise red
        RunFrames(emphasised, 2);
        uint pixel = emphasised.Frame[0];

        // Emphasising red darkens green and blue; red keeps its level (nesdev "NTSC video#Color emphasis").
        Assert.Equal((white >> 16) & 0xFF, (pixel >> 16) & 0xFF);
        Assert.True(((pixel >> 8) & 0xFF) < ((white >> 8) & 0xFF));
        Assert.True((pixel & 0xFF) < (white & 0xFF));
    }

    [Fact]
    public void Greyscale_Bit_Forces_The_Output_To_The_Grey_Column()
    {
        var ppu = Create();
        WriteVram(ppu, 0x3F00, 0x16);
        SetAddress(ppu, 0);
        ppu.WriteRegister(1, 0x01);
        RunFrames(ppu, 2);

        Assert.Equal(NesPalette.Ntsc[0x10], ppu.Frame[0]);
    }

    /// <summary>t = <paramref name="t"/> through $2006 (v = t as well), background on, one frame run so the pre-render copies have happened.</summary>
    private static void EnableRenderingWithT(Ppu2C02 ppu, int t)
    {
        SetAddress(ppu, t);
        ppu.WriteRegister(1, 0x0A);
        RunFrames(ppu, 1);
    }

    /// <summary>t from two $2005 writes only (v is not touched until the pre-render copy), background on, one frame run.</summary>
    private static void EnableRenderingWithScroll(Ppu2C02 ppu, int first, int second)
    {
        ppu.ReadRegister(2);
        ppu.WriteRegister(0, 0x00); // clears the nametable bits of t that the earlier $2006 writes left behind
        ppu.WriteRegister(5, (byte)first);
        ppu.WriteRegister(5, (byte)second);
        ppu.WriteRegister(1, 0x0A);
        RunFrames(ppu, 1);
    }

    private static void EnableBackgroundOnly(Ppu2C02 ppu)
    {
        SetAddress(ppu, 0);
        ppu.WriteRegister(5, 0);
        ppu.WriteRegister(5, 0);
        ppu.WriteRegister(1, 0x0A);
        RunFrames(ppu, 1);
    }

    private static void RunToLine(Ppu2C02 ppu, int scanline, int dot)
    {
        // The frame counter may be at any line: first leave the target position if the PPU is already past it.
        while (!(ppu.Scanline == scanline && ppu.Dot == dot))
        {
            ppu.RunTo(ppu.Clock + 1);
        }
    }
}
