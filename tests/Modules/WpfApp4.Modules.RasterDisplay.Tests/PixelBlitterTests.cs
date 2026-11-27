using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.RasterDisplay;
using Xunit;

namespace WpfApp4.Modules.RasterDisplay.Tests;

public sealed unsafe class PixelBlitterTests
{
    [Fact]
    public void ConvertIndexed8ToBgra32_HandlesUnrolledAndTailPixelsExactly()
    {
        uint[] palette = new uint[256];
        for (int i = 0; i < 256; i++)
        {
            palette[i] = 0xFF000000u | ((uint)i << 16) | ((uint)(255 - i) << 8) | (uint)(i ^ 0x5A);
        }

        const int width = 19; // Not divisible by 8 to exercise both 8x unroll and tail loop
        const int height = 3;
        const int srcStride = 24; // Padded stride
        const int dstStride = 20;

        byte[] src = new byte[srcStride * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                src[y * srcStride + x] = (byte)((y * 37 + x * 13) & 0xFF);
            }
        }

        uint[] dst = new uint[dstStride * height];

        fixed (byte* s = src)
        fixed (uint* d = dst)
        fixed (uint* p = palette)
        {
            PixelBlitter.ConvertIndexed8ToBgra32(s, d, p, width, height, srcStride, dstStride);
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte idx = src[y * srcStride + x];
                Assert.Equal(palette[idx], dst[y * dstStride + x]);
            }
        }
    }

    [Fact]
    public void ConvertRgb565ToBgra32_SimdMatchesScalarBitForBitAcrossOddWidths()
    {
        const int width = 23; // Exercises AVX2 (8x), SSE2 (4x), and scalar tail
        const int height = 4;
        ushort[] src = new ushort[width * height];

        // Seed pure primaries + full spectrum
        src[0] = 0x0000; // Black
        src[1] = 0xFFFF; // White
        src[2] = 0xF800; // Pure Red
        src[3] = 0x07E0; // Pure Green
        src[4] = 0x001F; // Pure Blue
        for (int i = 5; i < src.Length; i++)
        {
            src[i] = (ushort)((i * 2503 + 17) & 0xFFFF);
        }

        uint[] simdDst = new uint[width * height];
        uint[] scalarDst = new uint[width * height];

        fixed (ushort* s = src)
        fixed (uint* dSimd = simdDst)
        fixed (uint* dScalar = scalarDst)
        {
            PixelBlitter.ConvertRgb565ToBgra32(s, dSimd, width, height, width, width);
            PixelBlitter.ConvertRgb565ToBgra32Scalar(s, dScalar, width, height, width, width);
        }

        Assert.Equal(0xFF000000u, simdDst[0]);
        Assert.Equal(0xFFFFFFFFu, simdDst[1]);
        Assert.Equal(0xFFFF0000u, simdDst[2]);
        Assert.Equal(0xFF00FF00u, simdDst[3]);
        Assert.Equal(0xFF0000FFu, simdDst[4]);
        Assert.Equal(scalarDst, simdDst);
    }

    [Fact]
    public void BlitTransformed_AppliesCropAndRotationsAccurately()
    {
        // 4x3 source; crop 1px left -> 3x2 visible block:
        // [A, B, C]
        // [D, E, F]
        const int srcW = 4;
        const int srcH = 3;
        uint[] src = new uint[srcW * srcH];
        src[0 * srcW + 1] = 0xFF000001u; // A
        src[0 * srcW + 2] = 0xFF000002u; // B
        src[0 * srcW + 3] = 0xFF000003u; // C
        src[1 * srcW + 1] = 0xFF000004u; // D
        src[1 * srcW + 2] = 0xFF000005u; // E
        src[1 * srcW + 3] = 0xFF000006u; // F

        // Rotate 90° CW -> 2x3 output:
        // [D, A]
        // [E, B]
        // [F, C]
        uint[] dst90 = new uint[2 * 3];
        fixed (uint* s = src)
        fixed (uint* d = dst90)
        {
            PixelBlitter.BlitTransformed(s, d, srcW, cropLeft: 1, cropTop: 0, cropWidth: 3, cropHeight: 2, RasterRotation.Rotate90, dstStridePixels: 2);
        }

        Assert.Equal([0xFF000004u, 0xFF000001u, 0xFF000005u, 0xFF000002u, 0xFF000006u, 0xFF000003u], dst90);

        // Rotate 180° -> 3x2 output:
        // [F, E, D]
        // [C, B, A]
        uint[] dst180 = new uint[3 * 2];
        fixed (uint* s = src)
        fixed (uint* d = dst180)
        {
            PixelBlitter.BlitTransformed(s, d, srcW, cropLeft: 1, cropTop: 0, cropWidth: 3, cropHeight: 2, RasterRotation.Rotate180, dstStridePixels: 3);
        }

        Assert.Equal([0xFF000006u, 0xFF000005u, 0xFF000004u, 0xFF000003u, 0xFF000002u, 0xFF000001u], dst180);

        // Rotate 270° CW -> 2x3 output:
        // [C, F]
        // [B, E]
        // [A, D]
        uint[] dst270 = new uint[2 * 3];
        fixed (uint* s = src)
        fixed (uint* d = dst270)
        {
            PixelBlitter.BlitTransformed(s, d, srcW, cropLeft: 1, cropTop: 0, cropWidth: 3, cropHeight: 2, RasterRotation.Rotate270, dstStridePixels: 2);
        }

        Assert.Equal([0xFF000003u, 0xFF000006u, 0xFF000002u, 0xFF000005u, 0xFF000001u, 0xFF000004u], dst270);
    }

    [Fact]
    public void ApplyMonitorPhosphor_TransformsColorPixelsIntoAmberGreenAndBwMonochrome()
    {
        uint[] basePixels = [0xFF000000u, 0xFFFFFFFFu, 0xFFFF0000u, 0xFF00FF00u, 0xFF0000FFu];

        // Color mode leaves pixels untouched
        uint[] colorCopy = (uint[])basePixels.Clone();
        fixed (uint* ptr = colorCopy)
        {
            PixelBlitter.ApplyMonitorPhosphor(ptr, colorCopy.Length, 1, colorCopy.Length, RasterMonitorMode.Color);
        }
        Assert.Equal(basePixels, colorCopy);

        // Amber P3: bright pixel must be warm amber (R >= G > B)
        uint[] amber = (uint[])basePixels.Clone();
        fixed (uint* ptr = amber)
        {
            PixelBlitter.ApplyMonitorPhosphor(ptr, amber.Length, 1, amber.Length, RasterMonitorMode.MonochromeAmber);
        }
        uint amberWhite = amber[1];
        byte aR = (byte)(amberWhite >> 16), aG = (byte)(amberWhite >> 8), aB = (byte)amberWhite;
        Assert.True(aR >= aG && aG > aB);

        // Green P31: bright pixel must be green-dominant (G >= R && G >= B)
        uint[] green = (uint[])basePixels.Clone();
        fixed (uint* ptr = green)
        {
            PixelBlitter.ApplyMonitorPhosphor(ptr, green.Length, 1, green.Length, RasterMonitorMode.MonochromeGreen);
        }
        uint greenMid = green[3]; // pure green input -> bright green phosphor
        byte gR = (byte)(greenMid >> 16), gG = (byte)(greenMid >> 8), gB = (byte)greenMid;
        Assert.True(gG > gR && gG > gB);

        // B&W P4: bright pixel must be near-neutral white
        uint[] white = (uint[])basePixels.Clone();
        fixed (uint* ptr = white)
        {
            PixelBlitter.ApplyMonitorPhosphor(ptr, white.Length, 1, white.Length, RasterMonitorMode.MonochromeWhite);
        }
        Assert.Equal(0xFFFFFFFFu, white[1]);
    }
}
