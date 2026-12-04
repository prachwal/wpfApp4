using System.IO;
using WpfApp4.RasterDisplay.Glyphs;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class BuiltInRetroFontTests
{
    [Fact]
    public void LoadsEmbeddedSpleenWithAsciiAtItsOwnCodePoints()
    {
        RasterGlyphFont font = BuiltInRetroFont.Instance;

        Assert.Equal((8, 16, 256), (font.GlyphWidth, font.GlyphHeight, font.GlyphCount));
        Assert.All(font.GetGlyphRows(' ').ToArray(), row => Assert.Equal(0, row));
        Assert.Equal(
            [0x00, 0x00, 0x7C, 0xC6, 0xC6, 0xC6, 0xFE, 0xC6, 0xC6, 0xC6, 0xC6, 0xC6, 0x00, 0x00, 0x00, 0x00],
            font.GetGlyphRows('A').ToArray());
        for (char c = '!'; c <= '~'; c++)
        {
            Assert.Contains(font.GetGlyphRows(c).ToArray(), row => row != 0);
        }
    }

    [Fact]
    public void LicenceTravelsWithTheBuildOutput() =>
        Assert.Contains("Frederic Cambus", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "licenses", "Spleen-LICENSE.txt")), StringComparison.Ordinal);

    [Fact]
    public void Cp437Font_PutsBoxShadeAndBlockGlyphsAtTheirCp437Codes()
    {
        RasterGlyphFont cp437 = Cp437RetroFont.Instance;

        Assert.Equal((8, 16, 256), (cp437.GlyphWidth, cp437.GlyphHeight, cp437.GlyphCount));
        Assert.Equal(BuiltInRetroFont.Instance.GetGlyphRows('A').ToArray(), cp437.GetGlyphRows('A').ToArray());

        byte[] horizontal = cp437.GetGlyphRows(0xCD).ToArray();
        Assert.Contains(horizontal, row => row == 0xFF);
        Assert.NotEqual(BuiltInRetroFont.Instance.GetGlyphRows(0xCD).ToArray(), horizontal);
        foreach (int shade in new[] { 0xB0, 0xB1, 0xB2 })
        {
            Assert.Contains(cp437.GetGlyphRows(shade).ToArray(), row => row != 0);
        }

        Assert.All(cp437.GetGlyphRows(0xDB).ToArray(), row => Assert.Equal(0xFF, row));
    }
}
