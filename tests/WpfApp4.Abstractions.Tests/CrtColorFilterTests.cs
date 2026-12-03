using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class CrtColorFilterTests
{
    private const uint Black = 0xFF000000u;
    private const uint Red = 0xFFFF0000u;

    private static (uint R, uint G, uint B) Channels(uint pixel) => ((pixel >> 16) & 0xFF, (pixel >> 8) & 0xFF, pixel & 0xFF);

    [Fact]
    public void StrengthZero_IsOff_AndLeavesThePicture()
    {
        uint[] row = [Black, Red, Black];
        CrtColorFilter.Apply(row, 3, strengthPercent: 0, bleedPercent: 100, saturationPercent: 200);

        Assert.Equal([Black, Red, Black], row);
    }

    [Fact]
    public void NoBleedAndNeutralSaturation_LeavesThePictureEvenAtFullStrength()
    {
        uint[] row = [0xFF123456u, Red, 0xFF0A0B0Cu];
        uint[] before = [.. row];
        CrtColorFilter.Apply(row, 3, strengthPercent: 100, bleedPercent: 0, saturationPercent: 100);

        Assert.Equal(before, row);
    }

    [Fact]
    public void ZeroSaturation_TurnsARedPixelIntoItsLuma()
    {
        uint[] pixels = [Red];
        CrtColorFilter.Apply(pixels, 1, strengthPercent: 100, bleedPercent: 0, saturationPercent: 0);

        // Luma of pure red with the CRT coefficients: 0.299 * 255 = 76.
        Assert.Equal(0xFF4C4C4Cu, pixels[0]);
    }

    [Fact]
    public void FullBleed_SpreadsRedChromaIntoTheBlackNeighbour()
    {
        uint[] row = [Black, Red, Black];
        CrtColorFilter.Apply(row, 3, strengthPercent: 100, bleedPercent: 100, saturationPercent: 100);

        (uint r, uint g, uint b) = Channels(row[0]);
        Assert.InRange(r, 35u, 45u);
        Assert.Equal(0u, g);
        Assert.Equal(0u, b);
    }

    [Fact]
    public void Strength_MixesTheEffectLinearly()
    {
        uint[] full = [Black, Red, Black];
        CrtColorFilter.Apply(full, 3, strengthPercent: 100, bleedPercent: 100, saturationPercent: 100);
        uint[] half = [Black, Red, Black];
        CrtColorFilter.Apply(half, 3, strengthPercent: 50, bleedPercent: 100, saturationPercent: 100);

        uint fullRed = Channels(full[0]).R;
        uint halfRed = Channels(half[0]).R;
        Assert.InRange(halfRed, fullRed / 2 - 1, fullRed / 2 + 1);
    }

    [Fact]
    public void Bleed_DoesNotCrossRows()
    {
        // Row 0 is black; row 1 starts with red. The red of row 1 must not reach row 0.
        uint[] pixels = [Black, Black, Red, Black];
        CrtColorFilter.Apply(pixels, 2, strengthPercent: 100, bleedPercent: 100, saturationPercent: 100);

        Assert.Equal(Black, pixels[0]);
        Assert.Equal(Black, pixels[1]);
        Assert.True(Channels(pixels[3]).R > 0, "the black pixel right of the red one takes its colour");
    }

    [Fact]
    public void SingleColumn_IsFilteredWithoutIndexErrors()
    {
        uint[] pixels = [Red, Red];
        CrtColorFilter.Apply(pixels, 1, strengthPercent: 100, bleedPercent: 100, saturationPercent: 0);

        Assert.Equal(pixels[0], pixels[1]);
        Assert.Equal(0xFF4C4C4Cu, pixels[0]);
    }

    [Fact]
    public void OutOfRangeValues_AreClamped()
    {
        uint[] clamped = [Black, Red, Black];
        CrtColorFilter.Apply(clamped, 3, strengthPercent: 500, bleedPercent: 999, saturationPercent: -5);
        uint[] expected = [Black, Red, Black];
        CrtColorFilter.Apply(expected, 3, strengthPercent: 100, bleedPercent: 100, saturationPercent: 0);

        Assert.Equal(expected, clamped);
    }
}
