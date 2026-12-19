using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Tests.Devices.GameBoy;

public sealed class GameBoyPpuTests
{
    [Fact]
    public void DmgDisabledBackgroundUsesPaletteColorZero()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteRegister(0x47, 0x03); // Color 0 maps to black.
        ppu.WriteRegister(0x40, 0x90); // LCD on, background off.
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF000000), ppu.Framebuffer.Span[0]);
    }

    [Theory]
    [InlineData(false, 86, 90)]
    [InlineData(true, 84, 88)]
    public void FineScrollIsSampledDuringTheFirstVisibleFetch(bool isCgb, int earlyDot, int lateDot)
    {
        int[] Render(byte initial, int writeDot, byte value)
        {
            var ppu = new GameBoyPpu(isCgb: isCgb, dmgCompatibility: isCgb);
            ppu.WriteVram(0x8000, 0xA5);
            ppu.WriteVram(0x8001, 0x3C);
            ppu.WriteRegister(0x47, 0xE4);
            ppu.WriteRegister(0x43, initial);
            ppu.WriteRegister(0x40, 0x91);
            Tick(ppu, writeDot);
            ppu.WriteRegister(0x43, value);
            TickUntilHblank(ppu);
            return ppu.Framebuffer.Span[..GameBoyPpu.ScreenWidth].ToArray();
        }

        int[] unshifted = Render(0, 0, 0);
        int[] shifted = Render(2, 0, 2);
        Assert.False(unshifted.SequenceEqual(shifted));
        Assert.Equal(shifted, Render(0, earlyDot, 2));
        Assert.Equal(unshifted, Render(0, lateDot, 2));
    }

    [Fact]
    public void ClippedObjectFetchesBeforeTheFirstVisiblePixel()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteVram(0x8010, 0xFF);
        ppu.WriteVram(0x8011, 0xFF);
        ppu.WriteOam(0xFE00, 8); // The bottom half of a 16-pixel object is on line 0.
        ppu.WriteOam(0xFE01, 1); // Only its rightmost pixel is visible.
        ppu.WriteRegister(0x48, 0xE4);
        ppu.WriteRegister(0x40, 0x97);
        Tick(ppu, 96);
        var restored = new GameBoyPpu();
        restored.RestoreState(ppu.CaptureState());
        foreach (var device in new[] { ppu, restored })
        {
            device.WriteRegister(0x40, 0x93);
            TickUntilHblank(device);
            Assert.Equal(unchecked((int)0xFF000000), device.Framebuffer.Span[0]);
        }
    }

    [Fact]
    public void OamScanSamplesEntriesAsTheScanProgresses()
    {
        GameBoyPpu ppu = new();
        ppu.WriteVram(0x8010, 0xFF);
        ppu.WriteOamDma(0, 16); ppu.WriteOamDma(1, 8); ppu.WriteOamDma(2, 1);
        ppu.WriteRegister(0x48, 0xE4);
        ppu.WriteRegister(0x40, 0x92);
        Tick(ppu, 2);
        GameBoyPpu restored = new();
        restored.RestoreState(ppu.CaptureState());
        foreach (GameBoyPpu device in new[] { ppu, restored })
        {
            device.WriteOamDma(0, 0);
            device.WriteOamDma(4, 16); device.WriteOamDma(5, 16); device.WriteOamDma(6, 1);
            TickUntilHblank(device);
            Assert.Equal(unchecked((int)0xFFAAAAAA), device.Framebuffer.Span[0]);
            Assert.Equal(unchecked((int)0xFFAAAAAA), device.Framebuffer.Span[8]);
        }
        Assert.True(ppu.CaptureState().AsSpan().SequenceEqual(restored.CaptureState()));
    }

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
        Assert.False(ppu.VBlankInterrupt);
        Tick(ppu, 4);
        Assert.True(ppu.VBlankInterrupt);
        Tick(ppu, GameBoyPpu.DotsPerLine * 10 - 4);
        Assert.Equal(0, ppu.Line);
        Assert.Equal(2, ppu.Mode);
    }

    [Fact]
    public void CgbDmgCompatibilitySelectsObjectPalettesWithTheDmgFlag()
    {
        var ppu = new GameBoyPpu(isCgb: true, dmgCompatibility: true);
        ppu.WriteVram(0x8010, 0xFF);
        ppu.WriteOam(0xFE00, 16); ppu.WriteOam(0xFE01, 8); ppu.WriteOam(0xFE02, 1);
        ppu.WriteOam(0xFE04, 16); ppu.WriteOam(0xFE05, 16); ppu.WriteOam(0xFE06, 1); ppu.WriteOam(0xFE07, 0x10);
        ppu.WriteRegister(0x6A, 0x82);
        ppu.WriteRegister(0x6B, 0x1F); ppu.WriteRegister(0x6B, 0);
        ppu.WriteRegister(0x6A, 0x8A);
        ppu.WriteRegister(0x6B, 0); ppu.WriteRegister(0x6B, 0x7C);
        ppu.WriteRegister(0x48, 0xE4); ppu.WriteRegister(0x49, 0xE4);
        ppu.WriteRegister(0x40, 0x93);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFFFF0000), ppu.Framebuffer.Span[0]);
        Assert.Equal(unchecked((int)0xFF0000FF), ppu.Framebuffer.Span[8]);
    }

    [Fact]
    public void CgbDmgCompatibilityUsesDmgPaletteRegistersAndCgbColors()
    {
        var ppu = new GameBoyPpu(isCgb: true, dmgCompatibility: true);
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteRegister(0x68, 0x82);
        ppu.WriteRegister(0x69, 0x1F);
        ppu.WriteRegister(0x69, 0);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x40, 0x91);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFFFF0000), ppu.Framebuffer.Span[0]);

        var restored = new GameBoyPpu(isCgb: true, dmgCompatibility: true);
        restored.RestoreState(ppu.CaptureState());
        Assert.True(ppu.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));
        Assert.Throws<ArgumentException>(() => new GameBoyPpu(isCgb: true).RestoreState(ppu.CaptureState()));
    }

    [Fact]
    public void LyResetsBeforeTheLastVblankLineEnds()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteRegister(0x45, 0);
        ppu.WriteRegister(0x41, 0x40);
        ppu.WriteRegister(0x40, 0x80);
        Tick(ppu, 153 * GameBoyPpu.DotsPerLine + 3);
        ppu.ClearStatInterrupt();
        Assert.Equal(153, ppu.ReadRegister(0x44));
        Assert.Equal(0, ppu.ReadRegister(0x41) & 4);
        Tick(ppu, 1);
        Assert.Equal(0, ppu.ReadRegister(0x44));
        Assert.Equal(5, ppu.ReadRegister(0x41) & 7);
        Assert.True(ppu.StatInterrupt);
        Tick(ppu, GameBoyPpu.DotsPerLine - 4);
        Assert.Equal(0, ppu.ReadRegister(0x44));
        Assert.Equal(2, ppu.ReadRegister(0x41) & 3);
    }

    [Fact]
    public void OamStatPrecedesTheNextLineAndPulsesAtVblank()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteRegister(0x41, 0x20);
        ppu.WriteRegister(0x40, 0x80);
        Tick(ppu, 3);
        Assert.False(ppu.StatInterrupt);
        Tick(ppu, 1);
        Assert.True(ppu.StatInterrupt);
        ppu.ClearStatInterrupt();
        Tick(ppu, GameBoyPpu.DotsPerLine - 5);
        Assert.False(ppu.StatInterrupt);
        Tick(ppu, 1);
        Assert.True(ppu.StatInterrupt);
        Tick(ppu, GameBoyPpu.DotsPerLine * 143 - 1);
        ppu.ClearStatInterrupt();
        Tick(ppu, 2);
        Assert.False(ppu.StatInterrupt);
        Assert.False(ppu.VBlankInterrupt);
        Tick(ppu, 4);
        Assert.True(ppu.StatInterrupt);
        Assert.True(ppu.VBlankInterrupt);
        Tick(ppu, GameBoyPpu.DotsPerLine * 10 - 6);
        ppu.ClearStatInterrupt();
        Tick(ppu, 1);
        Assert.False(ppu.StatInterrupt);
        Tick(ppu, 3);
        Assert.False(ppu.StatInterrupt);
        Tick(ppu, 1);
        Assert.True(ppu.StatInterrupt); // Line 0 pulses four dots after VBlank.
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

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void StatWriteInHblankProducesOnlyTheDmgWritePulse(bool cgb, bool interrupt)
    {
        var ppu = new GameBoyPpu(isCgb: cgb);
        ppu.WriteRegister(0x45, 0xFF);
        ppu.WriteRegister(0x40, 0x80);
        Tick(ppu, 252);
        ppu.ClearStatInterrupt();
        ppu.WriteRegister(0x41, 0);
        Assert.Equal(interrupt, ppu.StatInterrupt);
        var restored = new GameBoyPpu(isCgb: cgb);
        restored.RestoreState(ppu.CaptureState());
        Tick(ppu, 4); Tick(restored, 4);
        Assert.Equal(ppu.CaptureState(), restored.CaptureState());
        ppu.ClearStatInterrupt();
        Tick(ppu, 1);
        Assert.False(ppu.StatInterrupt);
        ppu.WriteRegister(0x41, 0);
        Assert.Equal(interrupt, ppu.StatInterrupt);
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
    public void CgbOpriWritesDoNotChangeBootLatchedObjectPriority()
    {
        var source = new GameBoyPpu(isCgb: true);
        source.WriteRegister(0x6A, 0x82);
        source.WriteRegister(0x6B, 0x1F);
        source.WriteRegister(0x6B, 0x00); // Palette 0, color 1: red.
        source.WriteRegister(0x6A, 0x8A);
        source.WriteRegister(0x6B, 0x00);
        source.WriteRegister(0x6B, 0x7C); // Palette 1, color 1: blue.
        source.WriteVram(0x8000, 0xFF);
        source.WriteOam(0xFE00, 16); source.WriteOam(0xFE01, 12);
        source.WriteOam(0xFE04, 16); source.WriteOam(0xFE05, 10); source.WriteOam(0xFE07, 1);
        source.WriteRegister(0x6C, 1);
        Assert.Equal(0xFF, source.ReadRegister(0x6C));
        source.WriteRegister(0x40, 0x93);
        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(source.CaptureState());
        foreach (var ppu in new[] { source, restored })
        {
            Assert.Equal(0xFF, ppu.ReadRegister(0x6C));
            TickUntilHblank(ppu);
            Assert.Equal(unchecked((int)0xFFFF0000), ppu.Framebuffer.Span[4]);
        }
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
    public void BackgroundFetcherReadsTileBytesOnSeparateDots()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 90); // Tile number and low byte have been read, high byte has not.
        ppu.WriteVramDma(0x8000, 0);
        ppu.WriteVramDma(0x8001, 0xFF);
        Tick(ppu, 3);
        ppu.WriteVramDma(0x8001, 0);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF000000), ppu.Framebuffer.Span[0]);
    }

    [Fact]
    public void DmgMapSelectIsSampledWhenTheTileNumberIsRead()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x9800, 1);
        ppu.WriteVram(0x9C00, 2);
        ppu.WriteRegister(0x40, 0x91);
        byte[] state = ppu.CaptureState();
        int fetch = state.Length - 38;
        for (int dot = 0; dot < 100 && state[fetch] != 1; dot++)
        {
            ppu.TickDot();
            state = ppu.CaptureState();
        }
        Assert.Equal(1, state[fetch]);
        ppu.WriteRegister(0x40, 0x99);
        ppu.TickDot();
        Assert.Equal(2, ppu.CaptureState()[fetch + 36]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CgbMapSelectTakesEffectAfterOneDotAndRestores(bool saveBeforeFirstDot)
    {
        var ppu = new GameBoyPpu(isCgb: true);
        ppu.WriteVram(0x9800, 1);
        ppu.WriteVram(0x9C00, 2);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 80);
        ppu.WriteRegister(0x40, 0x99);
        if (!saveBeforeFirstDot) ppu.TickDot();
        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(ppu.CaptureState());
        Tick(ppu, saveBeforeFirstDot ? 2 : 1);
        Tick(restored, saveBeforeFirstDot ? 2 : 1);
        byte[] state = ppu.CaptureState();
        int fetch = state.Length - 41;
        Assert.Equal(1, state[fetch + 36]);
        Assert.Equal(state, restored.CaptureState());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CgbScxHighBitsReachTheFetcherAfterOneDotAndRestore(bool saveBeforeFirstDot)
    {
        var source = new GameBoyPpu(isCgb: true);
        source.WriteVram(0x9800, 1);
        source.WriteVram(0x9801, 2);
        source.WriteRegister(0x40, 0x91);
        Tick(source, 80);
        source.WriteRegister(0x43, 8);
        if (!saveBeforeFirstDot) source.TickDot();
        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(source.CaptureState());
        Tick(source, saveBeforeFirstDot ? 2 : 1);
        Tick(restored, saveBeforeFirstDot ? 2 : 1);
        byte[] state = source.CaptureState();
        int fetch = state.Length - 41;
        Assert.Equal(1, state[fetch + 36]);
        Assert.Equal(state, restored.CaptureState());
        Tick(source, 8);
        Tick(restored, 8);
        state = source.CaptureState();
        Assert.Equal(2, state[fetch + 36]);
        Assert.Equal(state, restored.CaptureState());
    }

    [Fact]
    public void CgbVersionTwelveSnapshotRestoresOpriFromLatchedPriority()
    {
        var source = new GameBoyPpu(isCgb: true, dmgCompatibility: true);
        byte[] previous = source.CaptureState();
        previous[4] = 12;
        previous[^(3 + 38 + 16 + 128 + 1)] &= 0xDF;
        var restored = new GameBoyPpu(isCgb: true, dmgCompatibility: true);
        restored.RestoreState(previous);
        Assert.Equal(0xFF, restored.ReadRegister(0x6C));
    }

    [Fact]
    public void CgbVersionElevenSnapshotRestoresWithoutScxDelay()
    {
        var source = new GameBoyPpu(isCgb: true);
        source.WriteRegister(0x40, 0x91);
        Tick(source, 80);
        byte[] previous = source.CaptureState();
        previous[4] = 11;
        previous[^2] &= 3;
        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(previous);
        Assert.Equal(source.CaptureState(), restored.CaptureState());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CgbFirstWindowTileSamplesMapAtTileRead(bool changeBeforeRead)
    {
        var source = new GameBoyPpu(isCgb: true);
        source.WriteVram(0x8010, 0xFF);
        source.WriteVram(0x9C00, 1);
        source.WriteRegister(0x68, 0x82);
        source.WriteRegister(0x69, 0);
        source.WriteRegister(0x69, 0);
        source.WriteRegister(0x4B, 7);
        source.WriteRegister(0x40, 0xB1);
        Tick(source, changeBeforeRead ? 93 : 94);
        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(source.CaptureState());
        foreach (var ppu in new[] { source, restored })
        {
            ppu.WriteRegister(0x40, 0xF1);
            TickUntilHblank(ppu);
            Assert.Equal(changeBeforeRead ? unchecked((int)0xFF000000) : unchecked((int)0xFFFFFFFF),
                ppu.Framebuffer.Span[0]);
        }
        Assert.True(source.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public void ScxHighBitsSampleAtRevisionSpecificTileFetchPhase(bool cgb, byte expected)
    {
        var ppu = new GameBoyPpu(isCgb: cgb);
        ppu.WriteVram(0x9800, 1);
        ppu.WriteVram(0x9801, 2);
        ppu.WriteRegister(0x40, 0x91);
        byte[] state = ppu.CaptureState();
        int fetch = state.Length - (cgb ? 41 : 38);
        for (int dot = 0; dot < 100 && (state[fetch] != 1 || state[fetch + 1] != 0); dot++)
        {
            ppu.TickDot();
            state = ppu.CaptureState();
        }
        Assert.Equal(1, state[fetch]);
        ppu.WriteRegister(0x43, 8);
        var restored = new GameBoyPpu(isCgb: cgb);
        restored.RestoreState(ppu.CaptureState());
        ppu.TickDot();
        restored.TickDot();
        state = ppu.CaptureState();
        Assert.Equal(expected, state[fetch + 36]);
        Assert.Equal(state, restored.CaptureState());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DmgTileSelectIsLatchedAtEachPlaneAddressPhase(bool high, bool beforeAddress)
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x9800, 1);
        ppu.WriteVram(0x8010, 0x35); ppu.WriteVram(0x8011, 0xA6);
        ppu.WriteVram(0x9010, 0xC3); ppu.WriteVram(0x9011, 0x5C);
        ppu.WriteRegister(0x40, 0x91);
        int phase = (high ? 4 : 2) + (beforeAddress ? 0 : 1);
        byte[] state = ppu.CaptureState();
        int fetch = state.Length - 38;
        for (int dot = 0; dot < 200 && (state[fetch] != phase || state[fetch + 36] != 1); dot++)
        {
            ppu.TickDot();
            state = ppu.CaptureState();
        }
        Assert.Equal(phase, state[fetch]);
        Assert.Equal(1, state[fetch + 36]);
        ppu.WriteRegister(0x40, 0x81);
        var restored = new GameBoyPpu();
        restored.RestoreState(ppu.CaptureState());
        int ticks = beforeAddress ? 2 : 1;
        Tick(ppu, ticks);
        Tick(restored, ticks);
        state = ppu.CaptureState();
        Assert.Equal(high ? (beforeAddress ? 0x5C : 0xA6) : (beforeAddress ? 0xC3 : 0x35),
            state[fetch + (high ? 6 : 5)]);
        Assert.Equal(state, restored.CaptureState());
    }

    [Theory]
    [InlineData(true, false, 0x01)]
    [InlineData(true, true, 0x01)]
    [InlineData(false, false, 0x35)]
    [InlineData(false, true, 0x35)]
    public void CgbTileSelectFallingEdgeDuringBitplaneReadUsesRevisionBehavior(bool revisionC, bool high, byte expected)
    {
        var ppu = new GameBoyPpu(isCgb: true, cgbRevisionC: revisionC);
        ppu.WriteVram(0x9800, 1);
        ppu.WriteVram(0x8010, 0x35);
        ppu.WriteVram(0x8011, 0xA6);
        ppu.WriteRegister(0x40, 0x91);
        int phase = high ? 5 : 3;
        byte[] state = ppu.CaptureState();
        int fetch = state.Length - 41;
        for (int dot = 0; dot < 200 && (state[fetch] != phase || state[fetch + 36] != 1); dot++)
        {
            ppu.TickDot();
            state = ppu.CaptureState();
        }
        Assert.Equal(phase, state[fetch]);
        Assert.Equal(1, state[fetch + 36]);
        ppu.WriteRegister(0x40, 0x81);
        var restored = new GameBoyPpu(isCgb: true, cgbRevisionC: revisionC);
        restored.RestoreState(ppu.CaptureState());
        ppu.TickDot();
        restored.TickDot();
        state = ppu.CaptureState();
        Assert.Equal(expected, state[fetch + (high ? 6 : 5)]);
        Assert.Equal(high && revisionC ? 0xA6 : 0x35, state[^1]);
        Assert.Equal(state, restored.CaptureState());
    }

    [Theory]
    [InlineData(false, 0x35)]
    [InlineData(true, 0xA6)]
    public void CgbTileSelectRisingEdgeDependsOnSpeedAndSurvivesRestore(bool doubleSpeed, byte expected)
    {
        var ppu = new GameBoyPpu(isCgb: true);
        ppu.WriteVram(0x9800, 1);
        ppu.WriteVram(0x9801, 2);
        ppu.WriteVram(0x9011, 0xA6);
        ppu.WriteVram(0x9020, 0x35);
        ppu.WriteRegister(0x40, 0x81);
        byte[] state = ppu.CaptureState();
        int fetch = state.Length - 41;
        for (int dot = 0; dot < 250 && (state[fetch] != 3 || state[fetch + 36] != 2); dot++)
        {
            ppu.TickDot();
            state = ppu.CaptureState();
        }
        Assert.Equal(3, state[fetch]);
        Assert.Equal(2, state[fetch + 36]);
        ppu.WriteRegister(0x40, 0x91, doubleSpeed);
        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(ppu.CaptureState());
        ppu.TickDot();
        restored.TickDot();
        state = ppu.CaptureState();
        Assert.Equal(expected, state[fetch + 5]);
        Assert.Equal(state, restored.CaptureState());
    }

    [Fact]
    public void CgbVersionTenSnapshotRestoresWithoutMapDelay()
    {
        var source = new GameBoyPpu(isCgb: true);
        source.WriteVram(0x9800, 1);
        source.WriteVram(0x9C00, 2);
        source.WriteRegister(0x40, 0x91);
        Tick(source, 80);
        source.WriteRegister(0x40, 0x99);
        byte[] previous = source.CaptureState();
        previous[4] = 10;
        int priority = previous.Length - 3 - 38 - 16 - 128 - 1;
        previous[priority] &= 1;
        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(previous);
        Tick(restored, 2);
        byte[] state = restored.CaptureState();
        Assert.Equal(2, state[state.Length - 41 + 36]);
    }

    [Fact]
    public void CgbVersionNineSnapshotRestoresScyDelayWithoutDataBusLatch()
    {
        var source = new GameBoyPpu(isCgb: true);
        source.WriteRegister(0x40, 0x91);
        Tick(source, 87);
        source.WriteRegister(0x42, 3);
        byte[] previous = source.CaptureState()[..^1];
        previous[4] = 9;
        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(previous);
        Assert.Equal(0, restored.CaptureState()[^1]);
        Tick(source, 2);
        Tick(restored, 2);
        Assert.Equal(source.CaptureState()[^3], restored.CaptureState()[^3]);
        Assert.Equal(source.CaptureState()[^2], restored.CaptureState()[^2]);
    }

    [Fact]
    public void CgbVersionEightSnapshotRestoresWithoutTileSelectGlitch()
    {
        var source = new GameBoyPpu(isCgb: true);
        source.WriteRegister(0x40, 0x91);
        Tick(source, 90);
        byte[] previous = source.CaptureState()[..^1];
        previous[4] = 8;
        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(previous);
        Tick(source, 200);
        Tick(restored, 200);
        Assert.Equal(source.CaptureState(), restored.CaptureState());
    }

    [Fact]
    public void SnapshotRestoresOddTileMapAddressDuringFetch()
    {
        var source = new GameBoyPpu();
        source.WriteVram(0x9801, 1);
        source.WriteVram(0x8010, 0xFF);
        source.WriteRegister(0x43, 8);
        source.WriteRegister(0x47, 0xE4);
        source.WriteRegister(0x40, 0x91);
        Tick(source, 87);
        var restored = new GameBoyPpu();
        restored.RestoreState(source.CaptureState());
        TickUntilHblank(source);
        TickUntilHblank(restored);
        Assert.True(source.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));
    }

    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 7)]
    public void PreviousSnapshotRestoresPendingTileFetch(bool cgb, byte version)
    {
        var source = new GameBoyPpu(cgb);
        source.WriteVram(0x9801, 1);
        source.WriteVram(0x8010, 0xFF);
        source.WriteRegister(0x43, 8);
        source.WriteRegister(0x47, 0xE4);
        if (cgb)
        {
            source.WriteRegister(0x68, 0x82);
            source.WriteRegister(0x69, 0xFF);
            source.WriteRegister(0x69, 0x7F);
        }
        source.WriteRegister(0x40, 0x91);
        Tick(source, 87);
        byte[] previous = source.CaptureState();
        if (cgb) Array.Resize(ref previous, previous.Length - 1);
        int transfer = previous.Length - 16 - 38 - (cgb ? 2 : 0);
        previous[4] = version;
        previous[transfer + 10] = 0; // Earlier snapshots incremented the tile counter after the read.
        previous[transfer + 16 + 3] = previous[transfer + 16 + 4] = 0;
        var restored = new GameBoyPpu(cgb);
        restored.RestoreState(previous);
        TickUntilHblank(source);
        TickUntilHblank(restored);
        Assert.True(source.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));
    }

    [Fact]
    public void DmgScyWriteBeforeTileNumberReadChangesTheMapRow()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x9800, 1);
        ppu.WriteVram(0x9820, 2);
        ppu.WriteVram(0x8010, 0xFF);
        ppu.WriteVram(0x8021, 0xFF);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 87);
        ppu.WriteRegister(0x42, 8);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF555555), ppu.Framebuffer.Span[0]);
    }

    [Fact]
    public void DmgScyWriteBeforeLowPlaneReadChangesTheRow()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteVram(0x8003, 0xFF);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 89); // Address setup precedes the low-plane data read.
        ppu.WriteRegister(0x42, 1);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF555555), ppu.Framebuffer.Span[0]);
    }

    [Fact]
    public void ScyCanChangeBetweenBitplaneReadsOnDmg()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteVram(0x8003, 0xFF);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 90);
        ppu.WriteRegister(0x42, 1);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF000000), ppu.Framebuffer.Span[0]);
    }

    [Fact]
    public void DmgHighPlaneKeepsItsAddressAfterSetup()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteVram(0x8003, 0xFF);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 92);
        ppu.WriteRegister(0x42, 1);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFFAAAAAA), ppu.Framebuffer.Span[0]);
    }

    [Fact]
    public void CgbRevisionCCanMixScyBitplanesAndRestoresItsRevision()
    {
        var ppu = new GameBoyPpu(isCgb: true, cgbRevisionC: true);
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteVram(0x8003, 0xFF);
        ppu.WriteRegister(0x68, 0x82);
        ppu.WriteRegister(0x69, 0); ppu.WriteRegister(0x69, 0);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 88);
        ppu.WriteRegister(0x42, 1);
        byte[] state = ppu.CaptureState();
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFFFFFFFF), ppu.Framebuffer.Span[0]);
        var restored = new GameBoyPpu(isCgb: true, cgbRevisionC: true);
        restored.RestoreState(state);
        TickUntilHblank(restored);
        Assert.True(ppu.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));
        Assert.Throws<ArgumentException>(() => new GameBoyPpu(isCgb: true).RestoreState(state));
    }

    [Fact]
    public void CgbLatchesScyAtTileNumberFetch()
    {
        var ppu = new GameBoyPpu(isCgb: true);
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteVram(0x8003, 0xFF);
        ppu.WriteRegister(0x68, 0x80);
        ppu.WriteRegister(0x69, 0xFF); ppu.WriteRegister(0x69, 0x7F);
        ppu.WriteRegister(0x69, 0x00); ppu.WriteRegister(0x69, 0x00);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 90);
        ppu.WriteRegister(0x42, 1);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF000000), ppu.Framebuffer.Span[0]);
    }

    [Fact]
    public void CgbScyWriteReachesTheFetcherAfterTwoDotsAndRestores()
    {
        var ppu = new GameBoyPpu(isCgb: true);
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteVram(0x8010, 0x00); ppu.WriteVram(0x8011, 0xFF);
        ppu.WriteVram(0x9820, 1);
        ppu.WriteRegister(0x68, 0x82);
        ppu.WriteRegister(0x69, 0); ppu.WriteRegister(0x69, 0);
        ppu.WriteRegister(0x69, 0xFF); ppu.WriteRegister(0x69, 0x7F);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 87);
        ppu.WriteRegister(0x42, 8);
        Assert.Equal(8, ppu.ReadRegister(0x42));
        byte[] state = ppu.CaptureState();
        TickUntilHblank(ppu);
        int firstPixel = ppu.Framebuffer.Span[0];
        Assert.Equal(unchecked((int)0xFF000000), firstPixel);
        ppu.RestoreState(state);
        TickUntilHblank(ppu);
        Assert.Equal(firstPixel, ppu.Framebuffer.Span[0]);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public void CgbScyDelayUsesCpuSpeedAndSurvivesRestore(bool doubleSpeed, int dots)
    {
        var source = new GameBoyPpu(isCgb: true);
        source.WriteRegister(0x42, 8, doubleSpeed);
        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(source.CaptureState());
        for (int i = 0; i < dots; i++)
        {
            Assert.Equal(0, source.CaptureState()[^3]);
            Assert.Equal(0, restored.CaptureState()[^3]);
            source.TickDot();
            restored.TickDot();
        }
        Assert.Equal(8, source.CaptureState()[^3]);
        Assert.Equal(8, restored.CaptureState()[^3]);
    }

    [Fact]
    public void CgbVersionSixSnapshotRestoresScyWithoutPendingDelay()
    {
        var source = new GameBoyPpu(isCgb: true);
        source.WriteRegister(0x42, 3);
        Tick(source, 2);
        byte[] previous = source.CaptureState()[..^3];
        previous[4] = 6;
        var restored = new GameBoyPpu(isCgb: true);
        restored.RestoreState(previous);
        Assert.Equal(3, restored.ReadRegister(0x42));
        Assert.Equal(3, restored.CaptureState()[^3]);
    }

    [Fact]
    public void CgbWindowDisableRetainsYConditionInDmgCompatibilityMode()
    {
        foreach (bool compatibility in new[] { false, true })
        {
            var ppu = new GameBoyPpu(isCgb: true, dmgCompatibility: compatibility);
            for (int row = 0; row < 8; row++) ppu.WriteVram((ushort)(0x8010 + row * 2), 0xFF);
            ppu.WriteVram(0x9C00, 1);
            ppu.WriteRegister(0x68, 0x82);
            ppu.WriteRegister(0x69, 0); ppu.WriteRegister(0x69, 0);
            ppu.WriteRegister(0x47, 0xFC);
            ppu.WriteRegister(0x4A, 0); ppu.WriteRegister(0x4B, 7);
            ppu.WriteRegister(0x40, 0xF1);
            Tick(ppu, GameBoyPpu.DotsPerLine);
            ppu.WriteRegister(0x40, 0xD1);
            ppu.WriteRegister(0x40, 0xF1);
            TickUntilHblank(ppu);
            Assert.Equal(compatibility ? unchecked((int)0xFF000000) : unchecked((int)0xFFFFFFFF),
                ppu.Framebuffer.Span[GameBoyPpu.ScreenWidth]);
        }
    }

    [Fact]
    public void WyLatchesEvenWhenWindowIsDisabled()
    {
        var ppu = new GameBoyPpu();
        for (int row = 0; row < 8; row++) ppu.WriteVram((ushort)(0x8000 + row * 2), 0xFF);
        for (int row = 0; row < 8; row++) ppu.WriteVram((ushort)(0x8011 + row * 2), 0xFF);
        ppu.WriteVram(0x9C00, 1);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x4A, 0);
        ppu.WriteRegister(0x4B, 7);
        ppu.WriteRegister(0x40, 0xD1);
        Tick(ppu, GameBoyPpu.DotsPerLine);
        ppu.WriteRegister(0x40, 0xF1);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF555555), ppu.Framebuffer.Span[GameBoyPpu.ScreenWidth]);
    }

    [Fact]
    public void WindowYConditionIsLatchedAtTheStartOfALine()
    {
        var ppu = new GameBoyPpu();
        for (int row = 0; row < 8; row++) ppu.WriteVram((ushort)(0x8000 + row * 2), 0xFF);
        ppu.WriteVram(0x8011, 0xFF);
        ppu.WriteVram(0x9C00, 1);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x4A, 10);
        ppu.WriteRegister(0x4B, 7);
        ppu.WriteRegister(0x40, 0xF1);
        Tick(ppu, GameBoyPpu.DotsPerLine);
        ppu.WriteRegister(0x4A, 0); // LY already passed WY without a match.
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFFAAAAAA), ppu.Framebuffer.Span[GameBoyPpu.ScreenWidth]);
    }

    [Fact]
    public void ClippedWindowContinuesWithTheNextTile()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteVram(0x8011, 0xFF);
        ppu.WriteVram(0x9C01, 1);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x4B, 4);
        ppu.WriteRegister(0x40, 0xF1);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFFAAAAAA), ppu.Framebuffer.Span[4]);
        Assert.Equal(unchecked((int)0xFF555555), ppu.Framebuffer.Span[5]);
    }

    [Theory]
    [InlineData(92, 0xFFAAAAAAu)]
    [InlineData(93, 0xFF555555u)]
    public void ChangingWxBeforeOrAfterTheWindowTileRead(int dot, uint expected)
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteVram(0x8011, 0xFF);
        ppu.WriteVram(0x9C00, 1);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x4B, 6);
        ppu.WriteRegister(0x40, 0xF1);
        Tick(ppu, dot);
        ppu.WriteRegister(0x4B, 4);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)expected), ppu.Framebuffer.Span[0]);
    }

    [Theory]
    [InlineData(109, 0xFFAAAAAAu)]
    [InlineData(110, 0xFF555555u)]
    public void ChangingWxCanCancelAWindowFetchInTheVisibleLine(int dot, uint expected)
    {
        var source = new GameBoyPpu();
        source.WriteVram(0x8000, 0xFF);
        source.WriteVram(0x8011, 0xFF);
        source.WriteVram(0x9C00, 1);
        source.WriteRegister(0x47, 0xE4);
        source.WriteRegister(0x4B, 23);
        source.WriteRegister(0x40, 0xF1);
        Tick(source, dot);
        var restored = new GameBoyPpu();
        restored.RestoreState(source.CaptureState());
        foreach (var ppu in new[] { source, restored })
        {
            ppu.WriteRegister(0x4B, 80);
            TickUntilHblank(ppu);
            Assert.Equal(unchecked((int)expected), ppu.Framebuffer.Span[16]);
        }
        Assert.True(source.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));
    }

    [Fact]
    public void Wx166AdvancesTheDmgWindowRowWithoutDisplayingIt()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8010, 0xFF);
        ppu.WriteVram(0x8013, 0xFF);
        ppu.WriteVram(0x9C00, 1);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x4B, 166);
        ppu.WriteRegister(0x40, 0xF1);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFFFFFFFF), ppu.Framebuffer.Span[159]);
        ppu.WriteRegister(0x4B, 7);
        Tick(ppu, GameBoyPpu.DotsPerLine - ppu.Dot);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF555555), ppu.Framebuffer.Span[GameBoyPpu.ScreenWidth]);
    }

    [Fact]
    public void Wx166AdvancesTheCgbWindowRow()
    {
        foreach (bool compatibility in new[] { false, true })
        {
            var ppu = new GameBoyPpu(isCgb: true, dmgCompatibility: compatibility);
            ppu.WriteRegister(0x4B, 166);
            ppu.WriteRegister(0x40, 0xF1);
            TickUntilHblank(ppu);
            Assert.Equal(1, ppu.CaptureState()[9]);
            ppu.WriteRegister(0x4B, 7);
            Tick(ppu, GameBoyPpu.DotsPerLine - ppu.Dot);
            TickUntilHblank(ppu);
            Assert.Equal(2, ppu.CaptureState()[9]);
        }
    }

    [Fact]
    public void DisablingWindowResumesBackgroundAtTheScreenColumn()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8010, 0xFF); // Background color 1.
        ppu.WriteVram(0x8021, 0xFF); // Background color 2.
        for (int column = 0; column < 32; column++) ppu.WriteVram((ushort)(0x9800 + column), (byte)(column == 8 ? 2 : 1));
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x4B, 47); // Window begins at x=40.
        ppu.WriteRegister(0x40, 0xF1);
        Tick(ppu, 150);
        ppu.WriteRegister(0x40, 0xD1);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF555555), ppu.Framebuffer.Span[64]);
    }

    [Fact]
    public void WindowDisableFinishesTileAndRetriggerUsesNextRow()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8011, 0xFF); // Window row 0: color 2.
        ppu.WriteVram(0x8012, 0xFF); // Window row 1: color 1.
        ppu.WriteVram(0x9C00, 1);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x4B, 7);
        ppu.WriteRegister(0x40, 0xF1);
        Tick(ppu, 100);
        ppu.WriteRegister(0x40, 0xD1);
        Tick(ppu, 12);
        ppu.WriteRegister(0x4B, 31);
        ppu.WriteRegister(0x40, 0xF1);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF555555), ppu.Framebuffer.Span[7]);
        Assert.Equal(unchecked((int)0xFFFFFFFF), ppu.Framebuffer.Span[16]);
        Assert.Equal(unchecked((int)0xFFAAAAAA), ppu.Framebuffer.Span[24]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void BackgroundAfterWindowIgnoresFineScrollAtTileBoundary(byte fineScroll)
    {
        static int[] Render(byte scroll)
        {
            var ppu = new GameBoyPpu();
            for (int tile = 0; tile < 4; tile++)
            {
                ppu.WriteVram((ushort)(0x8000 + tile * 16), (byte)((tile & 1) != 0 ? 255 : 0));
                ppu.WriteVram((ushort)(0x8001 + tile * 16), (byte)((tile & 2) != 0 ? 255 : 0));
            }
            for (int column = 0; column < 32; column++) ppu.WriteVram((ushort)(0x9800 + column), (byte)(column & 3));
            ppu.WriteRegister(0x47, 0xE4);
            ppu.WriteRegister(0x43, scroll);
            ppu.WriteRegister(0x4B, 7);
            ppu.WriteRegister(0x40, 0xF1);
            Tick(ppu, 150 + scroll);
            ppu.WriteRegister(0x40, 0xD1);
            TickUntilHblank(ppu);
            return ppu.Framebuffer.Span[..GameBoyPpu.ScreenWidth].ToArray();
        }

        Assert.Equal(Render(0), Render(fineScroll));
    }

    [Theory]
    [InlineData(0, 0xFFAAAAAAu)]
    [InlineData(1, 0xFF555555u)]
    public void WxZeroStartsBeforeFineScrollAdjustment(byte scx, uint expected)
    {
        var source = new GameBoyPpu();
        source.WriteVram(0x8000, 1);
        source.WriteVram(0x8011, 0xFF);
        source.WriteVram(0x9C01, 1);
        source.WriteRegister(0x47, 0xE4);
        source.WriteRegister(0x43, scx);
        source.WriteRegister(0x4B, 0);
        source.WriteRegister(0x40, 0xF1);
        Tick(source, 92);
        var restored = new GameBoyPpu();
        restored.RestoreState(source.CaptureState());
        TickUntilHblank(source);
        TickUntilHblank(restored);
        Assert.Equal(unchecked((int)expected), source.Framebuffer.Span[0]);
        Assert.True(source.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WxZeroSamplesScxWhenTheClippedWindowStarts(bool cgb)
    {
        static GameBoyPpu Create(bool cgb, byte scx)
        {
            var ppu = new GameBoyPpu(cgb, dmgCompatibility: cgb);
            ppu.WriteVram(0x8000, 0xFF);
            ppu.WriteRegister(0x47, 0xE4);
            ppu.WriteRegister(0x43, scx);
            ppu.WriteRegister(0x4B, 0);
            ppu.WriteRegister(0x40, 0xF1);
            return ppu;
        }

        var changed = Create(cgb, 0);
        var initial = Create(cgb, 1);
        Tick(changed, 85);
        changed.WriteRegister(0x43, 1);
        TickUntilHblank(changed);
        TickUntilHblank(initial);
        Assert.Equal(initial.Dot, changed.Dot);
        Assert.True(initial.Framebuffer.Span.SequenceEqual(changed.Framebuffer.Span));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovingWxToNextWindowTileInsertsZeroWithoutPoppingTile(bool cgb)
    {
        var ppu = new GameBoyPpu(cgb);
        ppu.WriteVram(0x8000, 0xFF);
        if (cgb)
        {
            ppu.WriteRegister(0x68, 0x82);
            ppu.WriteRegister(0x69, 0); ppu.WriteRegister(0x69, 0x7C);
        }
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x4B, 7);
        ppu.WriteRegister(0x40, 0xF1);
        Tick(ppu, 106);
        ppu.WriteRegister(0x4B, 15);
        TickUntilHblank(ppu);
        int tileColor = cgb ? unchecked((int)0xFF0000FF) : unchecked((int)0xFFAAAAAA);
        Assert.Equal(tileColor, ppu.Framebuffer.Span[7]);
        Assert.Equal(unchecked((int)0xFFFFFFFF), ppu.Framebuffer.Span[8]);
        Assert.Equal(tileColor, ppu.Framebuffer.Span[9]);
    }

    [Fact]
    public void ObjectTileAndFlagsAreReadAfterOamSearch()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8010, 0xFF); ppu.WriteVram(0x8011, 0xFF);
        ppu.WriteOam(0xFE00, 16); ppu.WriteOam(0xFE01, 8);
        ppu.WriteRegister(0x48, 0); ppu.WriteRegister(0x49, 0xE4);
        ppu.WriteRegister(0x40, 0x93);
        Tick(ppu, 90);
        ppu.WriteOamDma(2, 1); ppu.WriteOamDma(3, 0x10);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF000000), ppu.Framebuffer.Span[0]);
    }

    [Fact]
    public void DmgDisablingObjectsAbortsTheCurrentFetch()
    {
        var source = new GameBoyPpu();
        source.WriteVram(0x8010, 0xFF);
        source.WriteVram(0x8011, 0xFF);
        source.WriteOam(0xFE00, 16); source.WriteOam(0xFE01, 8); source.WriteOam(0xFE02, 1);
        source.WriteRegister(0x48, 0xE4);
        source.WriteRegister(0x40, 0x93);
        Tick(source, 101);
        var restored = new GameBoyPpu();
        restored.RestoreState(source.CaptureState());
        foreach (var ppu in new[] { source, restored })
        {
            ppu.WriteRegister(0x40, 0x91);
            ppu.WriteRegister(0x40, 0x93);
            TickUntilHblank(ppu);
            Assert.Equal(unchecked((int)0xFFFFFFFF), ppu.Framebuffer.Span[0]);
        }
        Assert.True(source.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));
    }

    [Fact]
    public void ObjectFetcherLatchesBytesDuringTheTransferStall()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteOam(0xFE00, 16);
        ppu.WriteOam(0xFE01, 8);
        ppu.WriteRegister(0x48, 0xE4);
        ppu.WriteRegister(0x40, 0x93);
        Tick(ppu, 102);
        ppu.WriteVramDma(0x8000, 0);
        ppu.WriteVramDma(0x8001, 0xFF);
        Tick(ppu, 2);
        ppu.WriteVramDma(0x8001, 0);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFF000000), ppu.Framebuffer.Span[0]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ObjectLowPlaneLatchHasDifferentDmgAndCgbPhases(bool isCgb, bool unchanged)
    {
        static int Render(bool cgb, bool change)
        {
            var ppu = new GameBoyPpu(isCgb: cgb, dmgCompatibility: cgb);
            ppu.WriteVram(0x8000, 0xFF);
            ppu.WriteOam(0xFE00, 16);
            ppu.WriteOam(0xFE01, 8);
            ppu.WriteRegister(0x48, 0xE4);
            if (cgb)
            {
                ppu.WriteRegister(0x6A, 0x82);
                ppu.WriteRegister(0x6B, 0x1F);
                ppu.WriteRegister(0x6B, 0);
            }
            ppu.WriteRegister(0x40, 0x93);
            Tick(ppu, 101);
            if (change) ppu.WriteVramDma(0x8000, 0);
            TickUntilHblank(ppu);
            return ppu.Framebuffer.Span[0];
        }

        Assert.Equal(unchanged, Render(isCgb, false) == Render(isCgb, true));
    }

    [Theory]
    [InlineData(false, 0xFFAAAAAAu)]
    [InlineData(true, 0xFF000000u)]
    public void ObjectSizeIsSampledForEachBitplane(bool changeSize, uint expected)
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8010, 0xFF); // Tile 1, low plane in 8x8 mode
        ppu.WriteVram(0x8001, 0xFF); // Tile 0, high plane in 8x16 mode
        ppu.WriteOam(0xFE00, 16);
        ppu.WriteOam(0xFE01, 8);
        ppu.WriteOam(0xFE02, 1);
        ppu.WriteRegister(0x48, 0xE4);
        ppu.WriteRegister(0x40, 0x93);
        Tick(ppu, 102);
        byte[] snapshot = ppu.CaptureState();
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (changeSize) ppu.WriteRegister(0x40, 0x97);
            TickUntilHblank(ppu);
            Assert.Equal(unchecked((int)expected), ppu.Framebuffer.Span[0]);
            ppu.RestoreState(snapshot);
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
        ppu.WriteVram(0x9803, 1);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x40, 0x91);
        Tick(ppu, 96);
        ppu.WriteRegister(0x43, 8);
        Tick(ppu, 18);
        Assert.Equal(unchecked((int)0xFFAAAAAA), ppu.Framebuffer.Span[7]);
        Assert.Equal(unchecked((int)0xFFAAAAAA), ppu.Framebuffer.Span[8]);
        Assert.Equal(unchecked((int)0xFF555555), ppu.Framebuffer.Span[16]);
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
    [InlineData(false, 86)]
    [InlineData(false, 89)]
    [InlineData(true, 91)]
    [InlineData(true, 98)]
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
        var current = source.CaptureState();
        if (cgb) Array.Resize(ref current, current.Length - 3);
        var state = current[..^(16 + 38)];
        state[4] = version;
        state[14] &= 0x0F;
        var restored = new GameBoyPpu(cgb);
        restored.RestoreState(state);
        Assert.Equal(source.Dot, restored.Dot);
        Assert.Equal(source.Mode, restored.Mode);
        Tick(restored, 400);
        Assert.Equal(1, restored.Line);
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    public void RestoreAcceptsPreviousTransferSnapshots(bool cgb, byte version)
    {
        var source = new GameBoyPpu(cgb);
        source.WriteRegister(0x40, 0x91);
        Tick(source, 100);
        var current = source.CaptureState();
        if (cgb) Array.Resize(ref current, current.Length - 3);
        var state = current[..^38];
        state[4] = version;
        state[14] &= 0x0F;
        var restored = new GameBoyPpu(cgb);
        restored.RestoreState(state);
        Assert.Equal(source.Dot, restored.Dot);
        Assert.Equal(source.Mode, restored.Mode);
        TickUntilHblank(restored);
        Assert.Equal(0, restored.Mode);
    }

    [Fact]
    public void DmgWindowCanStartOnePixelLateUnlessWxJustChanged()
    {
        foreach (bool changeWx in new[] { false, true })
        {
            var source = new GameBoyPpu();
            source.WriteVram(0x8000, 0xFF);
            source.WriteVram(0x8011, 0xFF);
            source.WriteVram(0x9C00, 1);
            source.WriteRegister(0x47, 0xE4);
            source.WriteRegister(0x4B, changeWx ? (byte)80 : (byte)23);
            source.WriteRegister(0x40, 0xD1);
            Tick(source, 109); // The normal WX=23 comparison has just passed.
            if (changeWx) source.WriteRegister(0x4B, 23);
            source.WriteRegister(0x40, 0xF1);
            var restored = new GameBoyPpu();
            restored.RestoreState(source.CaptureState());
            TickUntilHblank(source);
            TickUntilHblank(restored);
            Assert.Equal(unchecked((int)0xFFAAAAAAu), source.Framebuffer.Span[24]);
            Assert.Equal(unchecked((int)(changeWx ? 0xFFAAAAAAu : 0xFF555555u)), source.Framebuffer.Span[16]);
            Assert.True(source.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));
        }
    }

    [Fact]
    public void DmgLateWindowPreservesLcdPositionAcrossRestore()
    {
        var source = new GameBoyPpu();
        source.WriteVram(0x8000, 0xFF);
        source.WriteVram(0x8011, 0xFF);
        source.WriteVram(0x9C00, 1);
        source.WriteRegister(0x47, 0xE4);
        source.WriteRegister(0x4B, 23);
        source.WriteRegister(0x40, 0xD1);
        Tick(source, 109);
        source.WriteRegister(0x40, 0xF1);
        Tick(source, 8);
        var restored = new GameBoyPpu();
        restored.RestoreState(source.CaptureState());
        TickUntilHblank(source);
        TickUntilHblank(restored);
        Assert.True(source.Framebuffer.Span.SequenceEqual(restored.Framebuffer.Span));
    }

    [Fact]
    public void DmgWindowDisabledAtWxInsertsZeroWithoutConsumingBackground()
    {
        var ppu = new GameBoyPpu();
        ppu.WriteVram(0x8000, 0xFF);
        ppu.WriteRegister(0x47, 0xE4);
        ppu.WriteRegister(0x4A, 0);
        ppu.WriteRegister(0x4B, 23);
        ppu.WriteRegister(0x40, 0x91);
        TickUntilHblank(ppu);
        Assert.Equal(unchecked((int)0xFFFFFFFF), ppu.Framebuffer.Span[16]);
        Assert.Equal(unchecked((int)0xFFAAAAAA), ppu.Framebuffer.Span[17]);
    }

    [Fact]
    public void DmgDisablingWindowDuringFetchSuppressesInsertionAfterRestore()
    {
        var source = new GameBoyPpu();
        source.WriteVram(0x8000, 0xFF);
        source.WriteRegister(0x47, 0xE4);
        source.WriteRegister(0x4A, 0);
        source.WriteRegister(0x4B, 15);
        source.WriteRegister(0x40, 0xB1);
        for (int i = 0; i < 120 && (source.CaptureState()[^30] & 1) == 0; i++) source.TickDot();
        Assert.NotEqual(0, source.CaptureState()[^30] & 1);
        source.WriteRegister(0x40, 0x91);
        source.WriteRegister(0x4B, 31);
        var restored = new GameBoyPpu();
        restored.RestoreState(source.CaptureState());
        TickUntilHblank(source);
        TickUntilHblank(restored);
        Assert.Equal(unchecked((int)0xFFAAAAAA), source.Framebuffer.Span[24]);
        Assert.Equal(source.Framebuffer.Span[24], restored.Framebuffer.Span[24]);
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
