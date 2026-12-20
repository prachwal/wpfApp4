using WpfApp4.Emu.Abstractions.Keyboard;
using Xunit;

namespace WpfApp4.Emu.Abstractions.Tests;

public sealed class MatrixKeyboardMapTests
{
    [Fact]
    public void BaseKeysAndModifierChordsTrackPressCountsAndReleaseAll()
    {
        var map = new MatrixKeyboardMap(8, 8)
            .Map(PcKey.A, 1, 2)
            .Map(PcKey.LeftAlt, 7, 5) // e.g. Commodore C= / Funct key
            .MapChord(PcKey.D2, PcKeyModifiers.Shift, 7, 3, new MatrixKeyPosition(1, 7))
            .MapChord(PcKey.A, PcKeyModifiers.Meta, 1, 2, new MatrixKeyPosition(7, 5));

        // Base key
        Assert.True(map.SetPcKey(PcKey.A, PcKeyModifiers.None, true));
        Assert.True(map.IsPressed(1, 2));
        Assert.True(map.SetPcKey(PcKey.A, PcKeyModifiers.None, false));
        Assert.False(map.IsPressed(1, 2));

        // Chord releases its modifier even if PC Shift was released before D2
        Assert.True(map.SetPcKey(PcKey.D2, PcKeyModifiers.Shift, true));
        Assert.True(map.IsPressed(7, 3));
        Assert.True(map.IsPressed(1, 7));
        Assert.True(map.SetPcKey(PcKey.D2, PcKeyModifiers.None, false));
        Assert.False(map.IsPressed(7, 3));
        Assert.False(map.IsPressed(1, 7));

        // Shared modifier (LeftAlt held + Meta+A chord) uses reference counting
        Assert.True(map.SetPcKey(PcKey.LeftAlt, PcKeyModifiers.Alt, true));
        Assert.True(map.SetPcKey(PcKey.A, PcKeyModifiers.Meta, true));
        Assert.True(map.IsPressed(7, 5));
        Assert.True(map.SetPcKey(PcKey.A, PcKeyModifiers.None, false));
        Assert.True(map.IsPressed(7, 5)); // Still held by LeftAlt

        map.ReleaseAll();
        Assert.False(map.IsPressed(7, 5));
    }

    [Fact]
    public void PcKeyParserSupportsLegacyAndModifierAliases()
    {
        Assert.True(PcKeyParser.TryParse("D1", out var k1) && k1 == PcKey.D1);
        Assert.True(PcKeyParser.TryParse("Return", out var kRet) && kRet == PcKey.Enter);
        Assert.True(PcKeyParser.TryParse("LWin", out var kMeta) && kMeta == PcKey.LeftMeta);
        Assert.True(PcKeyParser.TryParse("Commodore", out var kCbm) && kCbm == PcKey.LeftAlt);
        Assert.False(PcKeyParser.TryParse("UnknownKeyXYZ", out _));
    }
}
