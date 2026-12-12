using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

/// <summary>
/// PPU sprites: evaluation, pattern fetches, priority, sprite 0 hit, the overflow flag and its hardware bug, OAM reads.
/// Reference: nesdev wiki "PPU sprite evaluation", "PPU OAM", "PPU rendering", "Sprite overflow bug", "PPU registers".
/// </summary>
public sealed class PpuSpriteTests
{
    private const int SolidTile = 0; // every pixel colour 1
    private const int DotTile = 1;   // only the top-left pixel (bit 7 of row 0), colour 1

    private static INesMapper CreateMapper() => NesMapperFactory.Create(
        new NesCartridge(0, 0, new byte[16 * 1024], [], 0, 0, 8 * 1024, 0, NesMirroring.Horizontal, false, false, 0, 0));

    private static Ppu2C02 Create()
    {
        var timing = NesRegionTiming.Ntsc;
        var ppu = new Ppu2C02(timing, CreateMapper());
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

    /// <summary>Patterns, palette and the OAM sprite (y, tile, attribute, x) most tests use; the rest of OAM stays $FF.</summary>
    private static Ppu2C02 Prepare(byte y = 20, byte tile = DotTile, byte attribute = 0, byte x = 10)
    {
        var ppu = Create();
        WriteVram(ppu, SolidTile * 16, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0);
        WriteVram(ppu, DotTile * 16, 0x80, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        WriteVram(ppu, 0x3F00, 0x0F, 0x30, 0x20, 0x10, 0x0F, 0x01, 0x02, 0x03);
        WriteVram(ppu, 0x3F10, 0x0F, 0x16, 0x27, 0x18, 0x0F, 0x11, 0x12, 0x13);
        SetSprite(ppu, 0, y, tile, attribute, x);
        return ppu;
    }

    private static void SetSprite(Ppu2C02 ppu, int index, byte y, byte tile, byte attribute, byte x)
    {
        ppu.Oam[(index * 4) + 0] = y;
        ppu.Oam[(index * 4) + 1] = tile;
        ppu.Oam[(index * 4) + 2] = attribute;
        ppu.Oam[(index * 4) + 3] = x;
    }

    /// <summary>Background palette 0 entry 1 is colour $30 (solid tile 0 fills the screen); nametable 0 is all tile 0.</summary>
    private static void Enable(Ppu2C02 ppu, byte mask)
    {
        SetAddress(ppu, 0);
        ppu.WriteRegister(5, 0);
        ppu.WriteRegister(5, 0);
        ppu.WriteRegister(1, mask);
    }

    /// <summary>Runs to the start of a fresh frame and then to the dot (<paramref name="scanline"/>, <paramref name="dot"/>), which is the last one executed.</summary>
    private static void RunToInFrame(Ppu2C02 ppu, int scanline, int dot)
    {
        int divisor = ppu.Timing.PpuDivisor;
        long frame = ppu.FrameCount;
        while (ppu.FrameCount == frame)
        {
            ppu.RunTo(ppu.Clock + divisor);
        }

        while (ppu.Scanline != scanline || ppu.Dot != dot)
        {
            ppu.RunTo(ppu.Clock + divisor);
        }
    }

    private static byte Status(Ppu2C02 ppu) => ppu.ReadRegister(2);

    private static uint Pixel(Ppu2C02 ppu, int x, int y) => ppu.Frame[(y * 256) + x];

    private static uint Color(int index) => NesPalette.Ntsc[index];

    [Fact]
    public void Sprite0_Hit_Set_When_Opaque_Pixels_Overlap_At_Scanline_21_Dot_11()
    {
        var ppu = Prepare();
        Enable(ppu, 0x1E);

        RunToInFrame(ppu, 21, 10);
        Assert.Equal(0, Status(ppu) & 0x40);

        RunToInFrame(ppu, 21, 11);
        Assert.Equal(0x40, Status(ppu) & 0x40);
    }

    [Fact]
    public void Sprite0_Hit_Is_Cleared_On_The_Prerender_Line()
    {
        var ppu = Prepare();
        Enable(ppu, 0x1E);
        RunToInFrame(ppu, 30, 0);
        Assert.Equal(0x40, Status(ppu) & 0x40);

        RunToInFrame(ppu, 0, 5); // the next frame: the pre-render line cleared the flag and the sprite is not yet on screen
        Assert.Equal(0, Status(ppu) & 0x60);
    }

    [Fact]
    public void Sprite0_Hit_Is_Cleared_At_Prerender_Dot_1()
    {
        var ppu = Prepare();
        Enable(ppu, 0x1E);
        RunToInFrame(ppu, 30, 0);
        Assert.Equal(0x40, Status(ppu) & 0x40);

        RunToInFrame(ppu, ppu.Timing.PreRenderLine, 0);
        Assert.Equal(0x40, Status(ppu) & 0x40);

        ppu.RunTo(ppu.Clock + ppu.Timing.PpuDivisor);

        Assert.Equal(ppu.Timing.PreRenderLine, ppu.Scanline);
        Assert.Equal(1, ppu.Dot);
        Assert.Equal(0, Status(ppu) & 0x40);
    }

    [Fact]
    public void Stale_Secondary_Oam_Can_Render_Sprite_Zero_On_Scanline_Zero()
    {
        var ppu = Prepare(y: 0, tile: 0xC6, x: 128);
        WriteVram(ppu, (0xC6 * 16) + 5, 0x80);
        Enable(ppu, 0x1E);

        RunToInFrame(ppu, 0, 256); // sprite zero is copied to secondary OAM for the next scanline
        ppu.WriteRegister(1, 0);   // preserve secondary OAM across the pre-render clear interval

        int preRenderLine = ppu.Timing.Scanlines - 1;
        while (ppu.Scanline != preRenderLine || ppu.Dot != 66)
        {
            ppu.RunTo(ppu.Clock + ppu.Timing.PpuDivisor);
        }

        ppu.WriteRegister(1, 0x1E);
        RunToInFrame(ppu, 0, 129);

        Assert.Equal(0x40, Status(ppu) & 0x40);
    }

    [Fact]
    public void Sprite0_Hit_Never_At_Dot_255()
    {
        // The pixel at screen x = 255 is drawn on dot 256; nesdev "PPU OAM": a hit is never detected at x = 255.
        var ppu = Prepare(x: 255);
        Enable(ppu, 0x1E);

        RunToInFrame(ppu, 100, 0);

        Assert.Equal(0, Status(ppu) & 0x40);
        Assert.Equal(Color(0x16), Pixel(ppu, 255, 21)); // the sprite is still drawn
    }

    [Fact]
    public void Sprite0_Hit_At_X_254_Is_Detected()
    {
        var ppu = Prepare(x: 254);
        Enable(ppu, 0x1E);

        RunToInFrame(ppu, 21, 254);
        Assert.Equal(0, Status(ppu) & 0x40);
        RunToInFrame(ppu, 21, 255);
        Assert.Equal(0x40, Status(ppu) & 0x40);
    }

    [Fact]
    public void Sprite0_Hit_Needs_An_Opaque_Background_Pixel()
    {
        var ppu = Prepare();
        WriteVram(ppu, SolidTile * 16, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0); // background becomes transparent
        Enable(ppu, 0x1E);

        RunToInFrame(ppu, 100, 0);

        Assert.Equal(0, Status(ppu) & 0x40);
        Assert.Equal(Color(0x16), Pixel(ppu, 10, 21));
    }

    [Fact]
    public void Sprite0_Hit_Needs_Both_Layers_Enabled()
    {
        var spritesOnly = Prepare();
        Enable(spritesOnly, 0x14);
        RunToInFrame(spritesOnly, 100, 0);
        Assert.Equal(0, Status(spritesOnly) & 0x40);

        var backgroundOnly = Prepare();
        Enable(backgroundOnly, 0x0A);
        RunToInFrame(backgroundOnly, 100, 0);
        Assert.Equal(0, Status(backgroundOnly) & 0x40);
    }

    [Fact]
    public void Sprite0_Hit_Blocked_By_Left_Column_Clip_Only_Inside_The_Clip()
    {
        var clipped = Prepare(x: 0);
        Enable(clipped, 0x18); // both left columns hidden
        RunToInFrame(clipped, 100, 0);
        Assert.Equal(0, Status(clipped) & 0x40);

        var half = Prepare(x: 0);
        Enable(half, 0x1A); // background shown, sprites clipped
        RunToInFrame(half, 100, 0);
        Assert.Equal(0, Status(half) & 0x40);

        var visible = Prepare(x: 0);
        Enable(visible, 0x1E);
        RunToInFrame(visible, 100, 0);
        Assert.Equal(0x40, Status(visible) & 0x40);

        var outside = Prepare(x: 8);
        Enable(outside, 0x18);
        RunToInFrame(outside, 100, 0);
        Assert.Equal(0x40, Status(outside) & 0x40);
    }

    [Fact]
    public void Left_Column_Clip_Hides_Sprite_Pixels_Under_8()
    {
        var ppu = Prepare(x: 0);
        Enable(ppu, 0x10); // sprites only, left 8 pixels hidden
        RunToInFrame(ppu, 30, 0);

        Assert.Equal(Color(0x0F), Pixel(ppu, 0, 21));
    }

    [Fact]
    public void Overflow_Flag_Set_On_Ninth_Sprite_On_A_Line()
    {
        var ppu = Prepare();
        for (int i = 0; i < 9; i++)
        {
            SetSprite(ppu, i, 20, DotTile, 0, (byte)(i * 8));
        }

        Enable(ppu, 0x1E);

        RunToInFrame(ppu, 20, 0);
        Assert.Equal(0, Status(ppu) & 0x20);
        RunToInFrame(ppu, 21, 0);
        Assert.Equal(0x20, Status(ppu) & 0x20);
    }

    [Fact]
    public void Overflow_Flag_Not_Set_With_Eight_Sprites()
    {
        var ppu = Prepare();
        for (int i = 0; i < 8; i++)
        {
            SetSprite(ppu, i, 20, DotTile, 0, (byte)(i * 8));
        }

        Enable(ppu, 0x1E);
        RunToInFrame(ppu, 100, 0);

        Assert.Equal(0, Status(ppu) & 0x20);
    }

    [Fact]
    public void Overflow_Flag_Cleared_On_The_Prerender_Line()
    {
        var ppu = Prepare();
        for (int i = 0; i < 9; i++)
        {
            SetSprite(ppu, i, 20, DotTile, 0, (byte)(i * 8));
        }

        Enable(ppu, 0x1E);
        RunToInFrame(ppu, 100, 0);
        Assert.Equal(0x20, Status(ppu) & 0x20);

        for (int i = 0; i < 9; i++)
        {
            SetSprite(ppu, i, 0xFF, 0xFF, 0xFF, 0xFF);
        }

        RunToInFrame(ppu, 100, 0);
        Assert.Equal(0, Status(ppu) & 0x20);
    }

    [Fact]
    public void Overflow_Bug_Evaluates_Diagonal_After_Eight()
    {
        // After eight sprites are found the PPU checks sprite n = 8 byte 0, then n = 9 byte 1, n = 10 byte 2 ...
        // (both counters increment). A false positive: sprite 9 has y = $FF but its tile byte (byte 1) is in range.
        var falsePositive = Prepare();
        for (int i = 0; i < 8; i++)
        {
            SetSprite(falsePositive, i, 20, DotTile, 0, (byte)(i * 8));
        }

        SetSprite(falsePositive, 8, 100, 0, 0, 0);
        SetSprite(falsePositive, 9, 0xFF, 20, 0xFF, 0xFF);
        Enable(falsePositive, 0x1E);
        RunToInFrame(falsePositive, 21, 0);
        Assert.Equal(0x20, Status(falsePositive) & 0x20);

        // A false negative: sprite 9 is in range (y = 20) but the diagonal reads its tile byte ($FF), then sprite 10 byte 2.
        var falseNegative = Prepare();
        for (int i = 0; i < 8; i++)
        {
            SetSprite(falseNegative, i, 20, DotTile, 0, (byte)(i * 8));
        }

        SetSprite(falseNegative, 8, 100, 0, 0, 0);
        SetSprite(falseNegative, 9, 20, 0xFF, 0xFF, 0xFF);
        Enable(falseNegative, 0x1E);
        RunToInFrame(falseNegative, 100, 0);
        Assert.Equal(0, Status(falseNegative) & 0x20);
    }

    [Fact]
    public void Sprite_Priority_Behind_Background()
    {
        var front = Prepare(attribute: 0x00);
        Enable(front, 0x1E);
        RunToInFrame(front, 30, 0);
        Assert.Equal(Color(0x16), Pixel(front, 10, 21)); // sprite palette 0 colour 1 over the opaque background

        var behind = Prepare(attribute: 0x20);
        Enable(behind, 0x1E);
        RunToInFrame(behind, 30, 0);
        Assert.Equal(Color(0x30), Pixel(behind, 10, 21)); // background colour 1 wins

        var behindTransparent = Prepare(attribute: 0x20);
        WriteVram(behindTransparent, SolidTile * 16, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        Enable(behindTransparent, 0x1E);
        RunToInFrame(behindTransparent, 30, 0);
        Assert.Equal(Color(0x16), Pixel(behindTransparent, 10, 21)); // transparent background lets the sprite show
    }

    [Fact]
    public void Sprite_Palette_Comes_From_Attribute_Bits_0_And_1()
    {
        var ppu = Prepare(attribute: 0x01);
        Enable(ppu, 0x14);
        RunToInFrame(ppu, 30, 0);

        Assert.Equal(Color(0x11), Pixel(ppu, 10, 21));
    }

    [Fact]
    public void Lower_Numbered_Sprite_Wins_Over_Higher_One()
    {
        var ppu = Prepare(attribute: 0x00);
        SetSprite(ppu, 1, 20, DotTile, 0x01, 10);
        Enable(ppu, 0x14);
        RunToInFrame(ppu, 30, 0);

        Assert.Equal(Color(0x16), Pixel(ppu, 10, 21));
    }

    [Fact]
    public void Flip_Horizontal_And_Vertical()
    {
        var plain = Prepare(attribute: 0x00);
        Enable(plain, 0x14);
        RunToInFrame(plain, 40, 0);
        Assert.Equal(Color(0x16), Pixel(plain, 10, 21));
        Assert.Equal(Color(0x0F), Pixel(plain, 17, 21));
        Assert.Equal(Color(0x0F), Pixel(plain, 10, 28));

        var horizontal = Prepare(attribute: 0x40);
        Enable(horizontal, 0x14);
        RunToInFrame(horizontal, 40, 0);
        Assert.Equal(Color(0x16), Pixel(horizontal, 17, 21));
        Assert.Equal(Color(0x0F), Pixel(horizontal, 10, 21));

        var vertical = Prepare(attribute: 0x80);
        Enable(vertical, 0x14);
        RunToInFrame(vertical, 40, 0);
        Assert.Equal(Color(0x16), Pixel(vertical, 10, 28));
        Assert.Equal(Color(0x0F), Pixel(vertical, 10, 21));

        var both = Prepare(attribute: 0xC0);
        Enable(both, 0x14);
        RunToInFrame(both, 40, 0);
        Assert.Equal(Color(0x16), Pixel(both, 17, 28));
        Assert.Equal(Color(0x0F), Pixel(both, 10, 21));
    }

    [Fact]
    public void Sprites_8x16_Use_Bank_From_Tile_Bit0()
    {
        var ppu = Prepare(tile: 0x03);
        ppu.WriteRegister(0, 0x20); // 8x16 sprites, background table bit and sprite table bit 3 are 0
        // Odd tile $03 selects the table at $1000 and shows tiles $02 (top) and $03 (bottom): their row 0 has a pixel.
        WriteVram(ppu, 0x1020, 0x80);
        WriteVram(ppu, 0x1030, 0x80);
        SetSprite(ppu, 1, 60, 0x02, 0, 100); // even tile $02: table $0000, tiles $02 and $03 there
        WriteVram(ppu, 0x0020, 0x40);
        WriteVram(ppu, 0x0030, 0x20);
        Enable(ppu, 0x14);
        RunToInFrame(ppu, 100, 0);

        Assert.Equal(Color(0x16), Pixel(ppu, 10, 21)); // top half, row 0
        Assert.Equal(Color(0x16), Pixel(ppu, 10, 29)); // bottom half, row 8 of the sprite
        Assert.Equal(Color(0x0F), Pixel(ppu, 10, 22));
        Assert.Equal(Color(0x16), Pixel(ppu, 101, 61)); // bank $0000: bit 6 of the row
        Assert.Equal(Color(0x16), Pixel(ppu, 102, 69));
    }

    [Fact]
    public void Sprites_8x16_Vertical_Flip_Swaps_The_Halves()
    {
        var ppu = Prepare(tile: 0x03, attribute: 0x80);
        ppu.WriteRegister(0, 0x20);
        WriteVram(ppu, 0x1020, 0x80); // top tile row 0: with the flip it appears on sprite row 15
        Enable(ppu, 0x14);
        RunToInFrame(ppu, 100, 0);

        Assert.Equal(Color(0x16), Pixel(ppu, 10, 36)); // y 20 + 1 + 15
        Assert.Equal(Color(0x0F), Pixel(ppu, 10, 21));
    }

    [Fact]
    public void Sprites_8x8_Use_Pattern_Table_From_2000_Bit3()
    {
        var ppu = Prepare();
        ppu.WriteRegister(0, 0x08);
        WriteVram(ppu, 0x1010, 0x01); // table $1000 tile 1: pixel in column 7
        Enable(ppu, 0x14);
        RunToInFrame(ppu, 100, 0);

        Assert.Equal(Color(0x16), Pixel(ppu, 17, 21));
        Assert.Equal(Color(0x0F), Pixel(ppu, 10, 21));
    }

    [Fact]
    public void Oam_Attribute_Bits_2_To_4_Read_As_Zero()
    {
        var ppu = Create();
        ppu.WriteRegister(3, 2);
        ppu.WriteRegister(4, 0xFF);
        ppu.WriteRegister(3, 2);
        Assert.Equal(0xE3, ppu.ReadRegister(4));

        ppu.WriteRegister(3, 1); // a tile byte keeps all its bits
        ppu.WriteRegister(4, 0xFF);
        ppu.WriteRegister(3, 1);
        Assert.Equal(0xFF, ppu.ReadRegister(4));
    }

    [Fact]
    public void OamDmaWrite_Stores_At_Oam_Address_And_Increments()
    {
        var ppu = Create();
        ppu.WriteRegister(3, 0x10);

        ppu.OamDmaWrite(0xAB);
        ppu.OamDmaWrite(0xCD);

        Assert.Equal(0xAB, ppu.Oam[0x10]);
        Assert.Equal(0xCD, ppu.Oam[0x11]);
    }

    [Fact]
    public void Read_2004_During_Secondary_Oam_Clear_Returns_FF()
    {
        var ppu = Prepare();
        ppu.WriteRegister(3, 0);
        Enable(ppu, 0x1E);

        RunToInFrame(ppu, 5, 30);

        Assert.Equal(0xFF, ppu.ReadRegister(4));
    }

    [Fact]
    public void Write_2004_During_Rendering_Does_Not_Store_And_Bumps_Address_By_4()
    {
        var ppu = Prepare();
        ppu.Oam[8] = 0x77;
        Enable(ppu, 0x1E);
        RunToInFrame(ppu, 30, 300); // past dot 257: OAMADDR is held at 0 by the sprite fetches

        ppu.WriteRegister(4, 0x55);
        ppu.WriteRegister(4, 0x55);
        ppu.WriteRegister(1, 0x00); // rendering off: plain reads again

        Assert.Equal(20, ppu.Oam[0]);
        Assert.Equal(0xFF, ppu.Oam[4]);
        Assert.Equal(0x77, ppu.ReadRegister(4)); // OAMADDR is 8: bumped by 4 twice
    }

    [Fact]
    public void Oam_Address_Is_Zero_After_Sprite_Fetch_Dots()
    {
        var ppu = Prepare();
        ppu.WriteRegister(3, 0x44);
        Enable(ppu, 0x1E);

        RunToInFrame(ppu, 30, 330);
        ppu.WriteRegister(1, 0x00); // rendering off so the read is plain
        Assert.Equal(ppu.Oam[0], ppu.ReadRegister(4));
    }

    [Fact]
    public void Sprites_Evaluated_Only_Up_To_Eight_Per_Line_Others_Are_Dropped()
    {
        var ppu = Prepare();
        for (int i = 0; i < 9; i++)
        {
            SetSprite(ppu, i, 20, DotTile, 0, (byte)(i * 16));
        }

        Enable(ppu, 0x14);
        RunToInFrame(ppu, 40, 0);

        Assert.Equal(Color(0x16), Pixel(ppu, 7 * 16, 21));
        Assert.Equal(Color(0x0F), Pixel(ppu, 8 * 16, 21)); // the ninth sprite does not appear
    }
}
