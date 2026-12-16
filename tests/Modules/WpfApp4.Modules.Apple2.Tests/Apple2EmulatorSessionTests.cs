using WpfApp4.Modules.Apple2.Services;
using WpfApp4.RasterDisplay.Glyphs;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2EmulatorSessionTests
{
    [Fact]
    public void DiagnosticFirmwareStartsAndTypesAKey()
    {
        Apple2EmulatorSession session = new();
        Assert.False(session.StepFrame());
        Assert.Contains("APPLE II READY 48K", session.ReadScreenText(), StringComparison.Ordinal);
        Assert.Equal(' ', session.ReadScreenText()[19]);

        Assert.True(session.TypeText("a"));
        Assert.False(session.StepFrame());
        Assert.Equal('A', session.ReadScreenText()[41]);
    }

    [Fact]
    public void CharacterRomBuildsInverseAndNormalGlyphs()
    {
        byte[] rom = new byte[2048];
        rom[0x3E * 8 + 1] = 0x10;
        RasterGlyphFont font = Apple2CharacterFont.Create(rom);

        Assert.Equal(7, font.GlyphWidth);
        Assert.Equal(8, font.GlyphHeight);
        Assert.Equal(0xFE, font.GetGlyphRows(0)[0]);
        Assert.Equal(0x00, font.GetGlyphRows(0x80)[0]);
        Assert.Equal(0x20, font.GetGlyphRows(0xBE)[1]);
    }

    [Fact]
    public void TypeTextAcceptsControlBForIntegerBasic()
    {
        Apple2EmulatorSession session = new();

        Assert.True(session.TypeText("\u0002\r"));
    }

    [Fact]
    public void SaveStatePreservesLanguageCardRam()
    {
        Apple2EmulatorSession session = new();
        Assert.True(session.SetLanguageCard(true));
        session.WriteMemory(0xC083, [0]);
        session.WriteMemory(0xC083, [0]);
        session.WriteMemory(0xD000, [0x57]);
        byte[] state = session.SaveState();
        session.WriteMemory(0xD000, [0x22]);

        session.LoadState(state);

        Assert.Equal(0x57, session.ReadMemory(0xD000, 1)[0]);
    }
}
