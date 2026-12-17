using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Tests.Devices.GameBoy;

public sealed class GameBoyPpuTests
{
    [Fact]
    public void LcdEnable_StartsOamScanAndLineHas456Dots()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteRegister(0x40, 0x80);

        Assert.Equal(2, ppu.Mode);
        Tick(ppu, 80);
        Assert.Equal(3, ppu.Mode);
        Tick(ppu, 172);
        Assert.Equal(0, ppu.Mode);
        Tick(ppu, 204);
        Assert.Equal(1, ppu.Line);
        Assert.Equal(2, ppu.Mode);
        Assert.Equal(0, ppu.Dot);
    }

    [Fact]
    public void VblankBeginsAtLine144AndFrameWrapsAfter154Lines()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteRegister(0x40, 0x80);

        Tick(ppu, GameBoyPpu.DotsPerLine * GameBoyPpu.ScreenHeight);

        Assert.Equal(144, ppu.Line);
        Assert.Equal(1, ppu.Mode);
        Assert.True(ppu.VBlankInterrupt);
        Tick(ppu, GameBoyPpu.DotsPerLine * 10);
        Assert.Equal(0, ppu.Line);
        Assert.Equal(2, ppu.Mode);
    }

    [Fact]
    public void VramIsBlockedDuringPixelTransferAndAvailableInHblank()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteRegister(0x40, 0x80);
        ppu.WriteVram(0x8000, 0x5A);
        Tick(ppu, 81);

        Assert.Equal(3, ppu.Mode);
        Assert.Equal(0xFF, ppu.ReadVram(0x8000));
        ppu.WriteVram(0x8000, 0xA5);
        Tick(ppu, 172);
        Assert.Equal(0, ppu.Mode);
        Assert.Equal(0x5A, ppu.ReadVram(0x8000));
    }

    [Fact]
    public void StatInterruptIsTriggeredOnRisingModeSignal()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteRegister(0x41, 0x08);
        ppu.WriteRegister(0x40, 0x80);

        Assert.False(ppu.StatInterrupt);
        Tick(ppu, 80);
        Assert.False(ppu.StatInterrupt);
        Tick(ppu, 172);
        Assert.True(ppu.StatInterrupt);
    }

    [Fact]
    public void BackgroundTileAndPaletteProduceExpectedPixels()
    {
        var ppu = new GameBoyPpu();
        // Tile 0 row 0: color IDs 1,2,3,0, ...
        ppu.WriteVram(0x8000, 0b1010_0000);
        ppu.WriteVram(0x8001, 0b0110_0000);
        ppu.WriteRegister(0x47, 0b11_10_01_00);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 252);

        var row = ppu.Framebuffer.Span[..GameBoyPpu.ScreenWidth];
        Assert.Equal(unchecked((int)0xFFAAAAAA), row[0]);
        Assert.Equal(unchecked((int)0xFF555555), row[1]);
        Assert.Equal(unchecked((int)0xFF000000), row[2]);
        Assert.Equal(unchecked((int)0xFFFFFFFF), row[3]);
    }

    [Fact]
    public void CaptureAndRestore_ResumesMidScanlineWithSameFrame()
    {
        var source = new GameBoyPpu();
        source.WriteVram(0x8000, 0xAA);
        source.WriteVram(0x8001, 0x55);
        source.WriteRegister(0x47, 0xE4);
        source.WriteRegister(0x41, 0x20);
        source.WriteRegister(0x40, 0x91);
        Tick(source, 137);
        var state = source.CaptureState();

        var restored = new GameBoyPpu();
        restored.RestoreState(state);

        Assert.Equal(source.Dot, restored.Dot);
        Assert.Equal(source.Line, restored.Line);
        Assert.Equal(source.Mode, restored.Mode);
        Assert.Equal(source.ReadRegister(0x41), restored.ReadRegister(0x41));
        Assert.Equal(source.ReadRegister(0x47), restored.ReadRegister(0x47));
        Assert.Equal(source.StatInterrupt, restored.StatInterrupt);
        Assert.Equal(source.VBlankInterrupt, restored.VBlankInterrupt);
        Assert.True(source.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));

        Tick(source, 200);
        Tick(restored, 200);
        Assert.Equal(source.Mode, restored.Mode);
        Assert.True(source.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));
    }

    [Fact]
    public void ObjectPixelUsesObjectPaletteAndPriority()
    {
        var ppu = new GameBoyPpu();
        // Sprite 0 at screen coordinate (0, 0), using tile 1 with color ID 1.
        ppu.WriteVram(0x8010, 0x80);
        ppu.WriteOam(0xFE00, 16);
        ppu.WriteOam(0xFE01, 8);
        ppu.WriteOam(0xFE02, 1);
        ppu.WriteRegister(0x48, 0x0C);
        ppu.WriteRegister(0x40, 0x82);
        TickUntilHblank(ppu);

        Assert.Equal(unchecked((int)0xFF000000), ppu.Framebuffer.Span[0]);
    }

    [Fact]
    public void RestoreState_RejectsInvalidHeaderAndLength()
    {
        var ppu = new GameBoyPpu();
        Assert.Throws<ArgumentException>(() => ppu.RestoreState(Array.Empty<byte>()));
        var state = ppu.CaptureState();
        state[4] = 2;
        Assert.Throws<ArgumentException>(() => ppu.RestoreState(state));
    }

    [Fact]
    public void OamIsBlockedInMode2AndMode3()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteOam(0xFE00, 0x21);
        ppu.WriteRegister(0x40, 0x80);
        Assert.Equal(0xFF, ppu.ReadOam(0xFE00));
        Tick(ppu, 80);
        Assert.Equal(0xFF, ppu.ReadOam(0xFE00));
        Tick(ppu, 172);
        Assert.Equal(0x21, ppu.ReadOam(0xFE00));
    }

    [Fact]
    public void CgbVramBank_And_BgTileAttributes_RenderRgb555PaletteAndFlip()
    {
        var ppu = new GameBoyPpu(isCgb: true);
        // Set BG palette 3 color 1 = pure red (0x001F), color 2 = pure green (0x03E0), color 3 = pure blue (0x7C00)
        // Index = 3 * 8 + 2 = 26, auto-increment bit 7 set -> 0x80 | 26 = 0x9A
        ppu.WriteRegister(0x68, 0x9A);
        ppu.WriteRegister(0x69, 0x1F); // color 1 lo
        ppu.WriteRegister(0x69, 0x00); // color 1 hi
        ppu.WriteRegister(0x69, 0xE0); // color 2 lo
        ppu.WriteRegister(0x69, 0x03); // color 2 hi
        ppu.WriteRegister(0x69, 0x00); // color 3 lo
        ppu.WriteRegister(0x69, 0x7C); // color 3 hi

        // Tile 1 in VRAM bank 1: row 0 has leftmost pixel = color 1, rightmost pixel = color 2
        ppu.WriteRegister(0x4F, 1);
        Assert.Equal(0xFF, ppu.ReadRegister(0x4F));
        ppu.WriteVram(0x8010, 0b1000_0000); // low plane
        ppu.WriteVram(0x8011, 0b0000_0001); // high plane
        // BG map (0,0) attributes in bank 1: palette 3 (0x03) | VRAM bank 1 (0x08) | X-flip (0x20) = 0x2B
        ppu.WriteVram(0x9800, 0x2B);

        ppu.WriteRegister(0x4F, 0);
        Assert.Equal(0xFE, ppu.ReadRegister(0x4F));
        ppu.WriteVram(0x9800, 1); // Tile 1 in map (0,0)
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 252);

        var row = ppu.Framebuffer.Span[..GameBoyPpu.ScreenWidth];
        // With X-flip, rightmost pixel (color 2 = green) moves to x=0, leftmost pixel (color 1 = red) moves to x=7
        Assert.Equal(unchecked((int)0xFF00FF00), row[0]);
        Assert.Equal(unchecked((int)0xFFFF0000), row[7]);
    }

    [Fact]
    public void CgbObjectPaletteAndBgPriority_WorkCorrectly()
    {
        var ppu = new GameBoyPpu(isCgb: true);
        // BG palette 0 color 1 = blue (0x7C00)
        ppu.WriteRegister(0x68, 0x82);
        ppu.WriteRegister(0x69, 0x00);
        ppu.WriteRegister(0x69, 0x7C);
        // OBJ palette 2 color 1 = red (0x001F), index = 2 * 8 + 2 = 18 -> 0x92
        ppu.WriteRegister(0x6A, 0x92);
        ppu.WriteRegister(0x6B, 0x1F);
        ppu.WriteRegister(0x6B, 0x00);

        // Tile 0 in bank 0: pixel 0..1 = color 1
        ppu.WriteVram(0x8000, 0b1100_0000);
        // BG map (0,0): priority bit 7 set -> BG color 1..3 stays above OBJ
        ppu.WriteRegister(0x4F, 1);
        ppu.WriteVram(0x9800, 0x80);
        // BG map (1,0): priority bit 7 clear -> OBJ draws above BG
        ppu.WriteVram(0x9801, 0x00);
        ppu.WriteRegister(0x4F, 0);

        // Sprite 0 at (0,0) and Sprite 1 at (8,0), both palette 2
        ppu.WriteOam(0xFE00, 16); ppu.WriteOam(0xFE01, 8); ppu.WriteOam(0xFE02, 0); ppu.WriteOam(0xFE03, 0x02);
        ppu.WriteOam(0xFE04, 16); ppu.WriteOam(0xFE05, 16); ppu.WriteOam(0xFE06, 0); ppu.WriteOam(0xFE07, 0x02);

        ppu.WriteRegister(0x40, 0x93);
        TickUntilHblank(ppu);

        var row = ppu.Framebuffer.Span[..GameBoyPpu.ScreenWidth];
        Assert.Equal(unchecked((int)0xFF0000FF), row[0]); // BG priority wins
        Assert.Equal(unchecked((int)0xFFFF0000), row[8]); // OBJ wins
    }

    [Fact]
    public void CgbCaptureAndRestore_PreservesVramBank1AndPalettes()
    {
        var source = new GameBoyPpu(isCgb: true);
        source.WriteRegister(0x4F, 1);
        source.WriteVram(0x8123, 0x5A);
        source.WriteRegister(0x68, 0x80);
        source.WriteRegister(0x69, 0x1F);
        source.WriteRegister(0x69, 0x00);
        var state = source.CaptureState();

        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(state);

        Assert.Equal(1, restored.VramBank);
        Assert.Equal(0x5A, restored.ReadVram(0x8123));
        restored.WriteRegister(0x68, 0x00);
        Assert.Equal(0x1F, restored.ReadRegister(0x69));
    }

    [Theory]
    [InlineData(false, 0, 0, 0, 252)]
    [InlineData(true, 7, 0, 0, 259)]
    [InlineData(false, 0, 8, 0, 263)]
    [InlineData(true, 3, 8, 0, 263)]
    [InlineData(false, 0, 0, 1, 263)]
    public void TransferLengthIncludesFineScrollAndObjectFetch(bool cgb, byte scx, byte spriteX, int offscreen, int hblankDot)
    {
        var ppu = new GameBoyPpu(cgb);
        ppu.WriteRegister(0x43, scx);
        if (spriteX != 0 || offscreen != 0)
        {
            ppu.WriteOam(0xFE00, 16);
            ppu.WriteOam(0xFE01, spriteX);
        }
        ppu.WriteRegister(0x40, 0x93);
        Tick(ppu, hblankDot - 1);
        Assert.Equal(3, ppu.Mode);
        ppu.TickDot();
        Assert.Equal(0, ppu.Mode);
        Assert.Equal(hblankDot, ppu.Dot);
        Tick(ppu, GameBoyPpu.DotsPerLine - hblankDot);
        Assert.Equal(1, ppu.Line);
        Assert.Equal(2, ppu.Mode);
    }

    [Theory]
    [InlineData(9, 269)] // Same tile pays the fetch alignment cost once.
    [InlineData(16, 274)] // A new tile pays it again.
    public void ObjectsInTheSameTileShareBackgroundAlignmentCost(byte secondX, int hblankDot)
    {
        var ppu = new GameBoyPpu();
        ppu.WriteOam(0xFE00, 16); ppu.WriteOam(0xFE01, 8);
        ppu.WriteOam(0xFE04, 16); ppu.WriteOam(0xFE05, secondX);
        ppu.WriteRegister(0x40, 0x93);
        TickUntilHblank(ppu);
        Assert.Equal(hblankDot, ppu.Dot);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WindowRestartDelaysHblankAndChangesPixels(bool cgb)
    {
        var ppu = new GameBoyPpu(cgb);
        ppu.WriteRegister(0x4A, 0);
        ppu.WriteRegister(0x4B, 15);
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteVram(0x8011, 0xFF);
        ppu.WriteVram(0x9C00, 1);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x40, 0xF1);
        TickUntilHblank(ppu);
        Assert.Equal(258, ppu.Dot);
        if (!cgb)
        {
            Assert.Equal(unchecked((int)0xFFAAAAAA), ppu.Framebuffer.Span[7]);
            Assert.Equal(unchecked((int)0xFF555555), ppu.Framebuffer.Span[8]);
        }
    }

    [Fact]
    public void BackgroundTileDataIsLatchedWhileDmgPaletteIsReadAtOutput()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 94);
        ppu.WriteVramDma(0x8000, 0);
        ppu.WriteVramDma(0x8001, 0xFF);
        ppu.WriteRegister(0x47, 0xEC);
        Tick(ppu, 158);
        var row = ppu.Framebuffer.Span;
        Assert.Equal(unchecked((int)0xFFAAAAAA), row[1]);
        Assert.Equal(unchecked((int)0xFF000000), row[2]);
        Assert.Equal(unchecked((int)0xFF555555), row[8]);
    }

    [Fact]
    public void ScrollChangesAffectTheNextTileFetch()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteVram(0x8011, 0xFF);
        ppu.WriteVram(0x9802, 1);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 94);
        ppu.WriteRegister(0x43, 8);
        Tick(ppu, 10);
        Assert.Equal(unchecked((int)0xFFAAAAAA), ppu.Framebuffer.Span[7]);
        Assert.Equal(unchecked((int)0xFF555555), ppu.Framebuffer.Span[8]);
    }

    [Theory]
    [InlineData(false, 0xFF000000)]
    [InlineData(true, 0xFFFF0000)]
    public void OverlappingObjectsUseDmgXOrCgbOamPriority(bool cgb, uint expected)
    {
        var ppu = new GameBoyPpu(cgb);
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteOam(0xFE00, 16); ppu.WriteOam(0xFE01, 12);
        ppu.WriteOam(0xFE04, 16); ppu.WriteOam(0xFE05, 8);
        ppu.WriteOam(0xFE07, cgb ? (byte)1 : (byte)0x10);
        if (cgb)
        {
            ppu.WriteRegister(0x6A, 0x82); ppu.WriteRegister(0x6B, 0x1F); ppu.WriteRegister(0x6B, 0);
            ppu.WriteRegister(0x6A, 0x8A); ppu.WriteRegister(0x6B, 0xE0); ppu.WriteRegister(0x6B, 3);
        }
        else
        {
            ppu.WriteRegister(0x48, 0xE4); ppu.WriteRegister(0x49, 0x0C);
        }
        ppu.WriteRegister(0x40, 0x82);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)expected), ppu.Framebuffer.Span[4]);
    }

    [Theory]
    [InlineData(false, 94)]
    [InlineData(false, 115)]
    [InlineData(true, 94)]
    [InlineData(true, 115)]
    public void SnapshotResumesDuringObjectAndWindowStalls(bool cgb, int dot)
    {
        var source = new GameBoyPpu(cgb);
        source.WriteVram(0x8000, 0xAA);
        source.WriteOam(0xFE00, 16); source.WriteOam(0xFE01, 8);
        source.WriteRegister(0x4A, 0); source.WriteRegister(0x4B, 15);
        source.WriteRegister(0x40, 0xB3);
        Tick(source, dot);
        var restored = new GameBoyPpu(cgb);
        restored.RestoreState(source.CaptureState());
        Tick(source, 400);
        Tick(restored, 400);
        Assert.True(source.CaptureState().AsSpan().SequenceEqual(restored.CaptureState()));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void RestoreAcceptsLegacySnapshots(bool cgb, byte version)
    {
        var source = new GameBoyPpu(cgb);
        source.WriteRegister(0x40, 0x91);
        Tick(source, 100);
        var state = source.CaptureState()[..^16];
        state[4] = version;
        var restored = new GameBoyPpu(cgb);
        restored.RestoreState(state);
        Assert.Equal(source.Dot, restored.Dot);
        Assert.Equal(source.Mode, restored.Mode);
        Tick(restored, 400);
        Assert.Equal(1, restored.Line);
    }

    private static void TickUntilHblank(GameBoyPpu ppu)
    {
        while (ppu.Mode != 0)
            ppu.TickDot();
    }

    private static void Tick(GameBoyPpu ppu, int dots)
    {
        for (var i = 0; i < dots; i++)
            ppu.TickDot();
    }
}
