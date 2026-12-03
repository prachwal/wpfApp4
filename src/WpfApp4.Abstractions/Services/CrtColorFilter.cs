using System.Runtime.CompilerServices;

namespace WpfApp4.Services;

/// <summary>
/// CRT colour adjustments on a BGRA32 framebuffer: horizontal chroma bleed (composite video carries colour with far less
/// bandwidth than luma, so colour smears sideways) and saturation. The luma (Y) is never touched; the effect is mixed into
/// the picture by <c>strength</c>. Taps follow the 9-sample chroma kernel of the CRT shader in the WpfApp reference
/// (Shaders/Crt.fx: weights 1-2-3-2-1), clamped at the row ends. Integer fixed-point arithmetic (8 fraction bits).
/// </summary>
public static class CrtColorFilter
{
    public const int MaxStrength = 100;
    public const int MaxBleed = 100;
    public const int NeutralSaturation = 100;
    public const int MaxSaturation = 200;

    /// <summary>
    /// Applies the effect in place. Does nothing when <paramref name="strengthPercent"/> is 0, or when bleed is 0 and
    /// saturation is neutral (the picture would not change), so the default settings cost one comparison per frame.
    /// </summary>
    // perf-reviewed 2026-12-03: zero allocations, one pass, a sliding window of 5 chroma samples (one new sample per
    // pixel) and integer fixed-point maths. Measured (Release, 384x272, best of 7 x 200 frames, copy included):
    // float, 5 samples per pixel 3.40 ms -> float sliding window 2.57 ms -> integer 1.50 ms; off = copy only 0.014 ms.
    // perf-todo: about 1.5 ms per frame when on (scalar); Vector128 over 4 pixels is the upgrade path if it shows on screen.
    public static void Apply(Span<uint> bgra, int width, int strengthPercent, int bleedPercent, int saturationPercent)
    {
        int strength = Math.Clamp(strengthPercent, 0, MaxStrength);
        int bleed = Math.Clamp(bleedPercent, 0, MaxBleed);
        int saturation = Math.Clamp(saturationPercent, 0, MaxSaturation);
        if (strength == 0 || width <= 0 || (bleed == 0 && saturation == NeutralSaturation))
        {
            return;
        }

        int mix = strength * 256 / 100;
        int bleedMix = bleed * 256 / 100;
        int sat = saturation * 256 / 100;
        int rows = bgra.Length / width;
        for (int row = 0; row < rows; row++)
        {
            FilterRow(bgra.Slice(row * width, width), mix, bleedMix, sat);
        }
    }

    private static void FilterRow(Span<uint> row, int mix, int bleedMix, int sat)
    {
        int last = row.Length - 1;
        // Window of chroma samples x-2 .. x+2, clamped at the row ends. Pixel x is read and then written, and the
        // sample taken for x+3 is still unfiltered, so the window never sees a filtered pixel.
        Sample t0 = Sample.Of(row[0]);
        Sample t1 = t0;
        Sample t2 = t0;
        Sample t3 = Sample.Of(row[Math.Min(1, last)]);
        Sample t4 = Sample.Of(row[Math.Min(2, last)]);
        for (int x = 0; x <= last; x++)
        {
            uint raw = row[x];
            int uSmooth = (t0.U + 2 * t1.U + 3 * t2.U + 2 * t3.U + t4.U) / 9;
            int vSmooth = (t0.V + 2 * t1.V + 3 * t2.V + 2 * t3.V + t4.V) / 9;
            int u = ((t2.U + (((uSmooth - t2.U) * bleedMix) >> 8)) * sat) >> 8;
            int v = ((t2.V + (((vSmooth - t2.V) * bleedMix) >> 8)) * sat) >> 8;
            int y = t2.Y;

            // Inverse of the YUV coefficients of the CRT shader (R = Y + 1.140 V, G = Y - 0.395 U - 0.581 V, B = Y + 2.032 U), in 1/256.
            int r = y + ((v * 292) >> 8);
            int g = y - ((u * 101 + v * 149) >> 8);
            int b = y + ((u * 520) >> 8);

            uint outR = Mix((raw >> 16) & 0xFF, r, mix);
            uint outG = Mix((raw >> 8) & 0xFF, g, mix);
            uint outB = Mix(raw & 0xFF, b, mix);
            row[x] = 0xFF000000u | (outR << 16) | (outG << 8) | outB;

            t0 = t1;
            t1 = t2;
            t2 = t3;
            t3 = t4;
            t4 = Sample.Of(row[Math.Min(x + 3, last)]);
        }
    }

    /// <summary>Y, U (0.492 x (B - Y)) and V (0.877 x (R - Y)) of one BGRA pixel, as integers.</summary>
    private readonly struct Sample
    {
        public readonly int Y;
        public readonly int U;
        public readonly int V;

        private Sample(int y, int u, int v)
        {
            Y = y;
            U = u;
            V = v;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Sample Of(uint bgra)
        {
            int r = (int)((bgra >> 16) & 0xFF);
            int g = (int)((bgra >> 8) & 0xFF);
            int b = (int)(bgra & 0xFF);
            int y = (77 * r + 150 * g + 29 * b) >> 8;
            return new Sample(y, ((b - y) * 126) >> 8, ((r - y) * 224) >> 8);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Mix(uint raw, int processed, int mix)
    {
        int value = (int)raw + (((processed - (int)raw) * mix) >> 8);
        return (uint)Math.Clamp(value, 0, 255);
    }
}
