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
        Tick(ppu, 252);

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

    private static void Tick(GameBoyPpu ppu, int dots)
    {
        for (var i = 0; i < dots; i++)
            ppu.TickDot();
    }
}
