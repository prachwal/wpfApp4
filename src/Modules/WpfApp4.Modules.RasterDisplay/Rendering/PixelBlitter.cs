using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using WpfApp4.RasterDisplay;

namespace WpfApp4.Modules.RasterDisplay.Rendering;

/// <summary>
/// High-throughput unsafe/SIMD pixel conversion and framebuffer blitting kernels.
/// Optimized for zero-allocation, zero-bounds-check hot paths.
/// </summary>
[SkipLocalsInit]
internal static unsafe class PixelBlitter
{
    private const int TileSize = 16;

    private static readonly uint[] AmberPhosphorLut = BuildPhosphorLut(
        bgR: 0x0C, bgG: 0x06, bgB: 0x00,
        midR: 0xFF, midG: 0xA8, midB: 0x00,
        hiR: 0xFF, hiG: 0xE8, hiB: 0x99);

    private static readonly uint[] GreenPhosphorLut = BuildPhosphorLut(
        bgR: 0x00, bgG: 0x0E, bgB: 0x05,
        midR: 0x28, midG: 0xF0, midB: 0x58,
        hiR: 0xC8, hiG: 0xFF, hiB: 0xD8);

    private static readonly uint[] WhitePhosphorLut = BuildPhosphorLut(
        bgR: 0x08, bgG: 0x08, bgB: 0x0A,
        midR: 0xD8, midG: 0xDC, midB: 0xE2,
        hiR: 0xFF, hiG: 0xFF, hiB: 0xFF);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void ApplyMonitorPhosphor(
        uint* buffer,
        int width,
        int height,
        int stridePixels,
        RasterMonitorMode mode)
    {
        if (mode == RasterMonitorMode.Color)
        {
            return;
        }

        uint[] lutArray = mode switch
        {
            RasterMonitorMode.MonochromeAmber => AmberPhosphorLut,
            RasterMonitorMode.MonochromeGreen => GreenPhosphorLut,
            RasterMonitorMode.MonochromeWhite => WhitePhosphorLut,
            _ => WhitePhosphorLut
        };

        fixed (uint* lut = lutArray)
        {
            for (int y = 0; y < height; y++)
            {
                uint* row = buffer + (nint)y * stridePixels;
                int x = 0;
                int unrolledEnd = width - 3;

                for (; x < unrolledEnd; x += 4)
                {
                    row[x] = lut[ComputeLuma(row[x])];
                    row[x + 1] = lut[ComputeLuma(row[x + 1])];
                    row[x + 2] = lut[ComputeLuma(row[x + 2])];
                    row[x + 3] = lut[ComputeLuma(row[x + 3])];
                }

                for (; x < width; x++)
                {
                    row[x] = lut[ComputeLuma(row[x])];
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ComputeLuma(uint bgra)
    {
        uint b = bgra & 0xFFu;
        uint g = (bgra >> 8) & 0xFFu;
        uint r = (bgra >> 16) & 0xFFu;
        return (r * 77u + g * 150u + b * 29u) >> 8;
    }

    private static uint[] BuildPhosphorLut(
        byte bgR, byte bgG, byte bgB,
        byte midR, byte midG, byte midB,
        byte hiR, byte hiG, byte hiB)
    {
        uint[] lut = GC.AllocateUninitializedArray<uint>(256, pinned: true);
        for (int i = 0; i < 256; i++)
        {
            double t = i / 255.0;
            byte r;
            byte g;
            byte b;
            if (t <= 0.78)
            {
                double u = t / 0.78;
                r = (byte)(bgR + (midR - bgR) * u);
                g = (byte)(bgG + (midG - bgG) * u);
                b = (byte)(bgB + (midB - bgB) * u);
            }
            else
            {
                double u = (t - 0.78) / 0.22;
                r = (byte)(midR + (hiR - midR) * u);
                g = (byte)(midG + (hiG - midG) * u);
                b = (byte)(midB + (hiB - midB) * u);
            }

            lut[i] = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
        }

        return lut;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    public static void CopyBgra32(
        byte* src,
        uint* dst,
        int width,
        int height,
        int srcStrideBytes,
        int dstStridePixels)
    {
        int rowBytes = width * sizeof(uint);
        int dstStrideBytes = dstStridePixels * sizeof(uint);

        if (srcStrideBytes == rowBytes && dstStrideBytes == rowBytes)
        {
            nuint totalBytes = (nuint)(uint)height * (nuint)(uint)rowBytes;
            Buffer.MemoryCopy(src, dst, totalBytes, totalBytes);
            return;
        }

        byte* dstBytes = (byte*)dst;
        nuint copyBytes = (nuint)(uint)rowBytes;
        for (int y = 0; y < height; y++)
        {
            Buffer.MemoryCopy(src, dstBytes, copyBytes, copyBytes);
            src += srcStrideBytes;
            dstBytes += dstStrideBytes;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    public static void ConvertIndexed8ToBgra32(
        byte* src,
        uint* dst,
        uint* palette256,
        int width,
        int height,
        int srcStrideBytes,
        int dstStridePixels)
    {
        for (int y = 0; y < height; y++)
        {
            byte* s = src + (nint)y * srcStrideBytes;
            uint* d = dst + (nint)y * dstStridePixels;
            int x = 0;

            int unrolledEnd = width - 7;
            for (; x < unrolledEnd; x += 8)
            {
                d[0] = palette256[s[0]];
                d[1] = palette256[s[1]];
                d[2] = palette256[s[2]];
                d[3] = palette256[s[3]];
                d[4] = palette256[s[4]];
                d[5] = palette256[s[5]];
                d[6] = palette256[s[6]];
                d[7] = palette256[s[7]];
                s += 8;
                d += 8;
            }

            for (; x < width; x++)
            {
                *d++ = palette256[*s++];
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void ConvertRgb565ToBgra32(
        ushort* src,
        uint* dst,
        int width,
        int height,
        int srcStridePixels,
        int dstStridePixels)
    {
        if (Avx2.IsSupported && width >= 8)
        {
            ConvertRgb565ToBgra32Avx2(src, dst, width, height, srcStridePixels, dstStridePixels);
            return;
        }

        if (Sse2.IsSupported && width >= 4)
        {
            ConvertRgb565ToBgra32Sse2(src, dst, width, height, srcStridePixels, dstStridePixels);
            return;
        }

        ConvertRgb565ToBgra32Scalar(src, dst, width, height, srcStridePixels, dstStridePixels);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ConvertRgb565ToBgra32Avx2(
        ushort* src,
        uint* dst,
        int width,
        int height,
        int srcStridePixels,
        int dstStridePixels)
    {
        Vector256<int> mask5 = Vector256.Create(0x1F);
        Vector256<int> mask6 = Vector256.Create(0x3F);
        Vector256<int> alpha = Vector256.Create(unchecked((int)0xFF000000));

        for (int y = 0; y < height; y++)
        {
            ushort* s = src + (nint)y * srcStridePixels;
            uint* d = dst + (nint)y * dstStridePixels;
            int x = 0;

            int vecEnd = width - 7;
            for (; x < vecEnd; x += 8)
            {
                Vector128<ushort> packed = Sse2.LoadVector128(s + x);
                Vector256<int> v = Avx2.ConvertToVector256Int32(packed);

                // R: bits 11..15 -> 8-bit: (r5 << 3) | (r5 >> 2)
                Vector256<int> r5 = Avx2.ShiftRightLogical(v, 11);
                Vector256<int> r8 = Avx2.Or(Avx2.ShiftLeftLogical(r5, 3), Avx2.ShiftRightLogical(r5, 2));

                // G: bits 5..10 -> 8-bit: (g6 << 2) | (g6 >> 4)
                Vector256<int> g6 = Avx2.And(Avx2.ShiftRightLogical(v, 5), mask6);
                Vector256<int> g8 = Avx2.Or(Avx2.ShiftLeftLogical(g6, 2), Avx2.ShiftRightLogical(g6, 4));

                // B: bits 0..4 -> 8-bit: (b5 << 3) | (b5 >> 2)
                Vector256<int> b5 = Avx2.And(v, mask5);
                Vector256<int> b8 = Avx2.Or(Avx2.ShiftLeftLogical(b5, 3), Avx2.ShiftRightLogical(b5, 2));

                Vector256<int> bgra = Avx2.Or(
                    Avx2.Or(alpha, Avx2.ShiftLeftLogical(r8, 16)),
                    Avx2.Or(Avx2.ShiftLeftLogical(g8, 8), b8));

                Avx.Store((int*)(d + x), bgra);
            }

            for (; x < width; x++)
            {
                d[x] = ExpandRgb565Scalar(s[x]);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ConvertRgb565ToBgra32Sse2(
        ushort* src,
        uint* dst,
        int width,
        int height,
        int srcStridePixels,
        int dstStridePixels)
    {
        Vector128<int> mask5 = Vector128.Create(0x1F);
        Vector128<int> mask6 = Vector128.Create(0x3F);
        Vector128<int> alpha = Vector128.Create(unchecked((int)0xFF000000));
        Vector128<ushort> zero = Vector128<ushort>.Zero;

        for (int y = 0; y < height; y++)
        {
            ushort* s = src + (nint)y * srcStridePixels;
            uint* d = dst + (nint)y * dstStridePixels;
            int x = 0;

            int vecEnd = width - 3;
            for (; x < vecEnd; x += 4)
            {
                Vector128<ushort> packed = Vector128.CreateScalarUnsafe(*(ulong*)(s + x)).AsUInt16();
                Vector128<int> v = Sse2.UnpackLow(packed, zero).AsInt32();

                Vector128<int> r5 = Sse2.ShiftRightLogical(v, 11);
                Vector128<int> r8 = Sse2.Or(Sse2.ShiftLeftLogical(r5, 3), Sse2.ShiftRightLogical(r5, 2));

                Vector128<int> g6 = Sse2.And(Sse2.ShiftRightLogical(v, 5), mask6);
                Vector128<int> g8 = Sse2.Or(Sse2.ShiftLeftLogical(g6, 2), Sse2.ShiftRightLogical(g6, 4));

                Vector128<int> b5 = Sse2.And(v, mask5);
                Vector128<int> b8 = Sse2.Or(Sse2.ShiftLeftLogical(b5, 3), Sse2.ShiftRightLogical(b5, 2));

                Vector128<int> bgra = Sse2.Or(
                    Sse2.Or(alpha, Sse2.ShiftLeftLogical(r8, 16)),
                    Sse2.Or(Sse2.ShiftLeftLogical(g8, 8), b8));

                Sse2.Store((int*)(d + x), bgra);
            }

            for (; x < width; x++)
            {
                d[x] = ExpandRgb565Scalar(s[x]);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void ConvertRgb565ToBgra32Scalar(
        ushort* src,
        uint* dst,
        int width,
        int height,
        int srcStridePixels,
        int dstStridePixels)
    {
        for (int y = 0; y < height; y++)
        {
            ushort* s = src + (nint)y * srcStridePixels;
            uint* d = dst + (nint)y * dstStridePixels;
            int x = 0;

            int unrolledEnd = width - 3;
            for (; x < unrolledEnd; x += 4)
            {
                d[x] = ExpandRgb565Scalar(s[x]);
                d[x + 1] = ExpandRgb565Scalar(s[x + 1]);
                d[x + 2] = ExpandRgb565Scalar(s[x + 2]);
                d[x + 3] = ExpandRgb565Scalar(s[x + 3]);
            }

            for (; x < width; x++)
            {
                d[x] = ExpandRgb565Scalar(s[x]);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ExpandRgb565Scalar(ushort px)
    {
        uint r5 = (uint)(px >> 11);
        uint g6 = (uint)((px >> 5) & 0x3F);
        uint b5 = (uint)(px & 0x1F);

        uint r8 = (r5 << 3) | (r5 >> 2);
        uint g8 = (g6 << 2) | (g6 >> 4);
        uint b8 = (b5 << 3) | (b5 >> 2);

        return 0xFF000000u | (r8 << 16) | (g8 << 8) | b8;
    }

    /// <summary>
    /// Blits a BGRA32 source buffer to a destination WriteableBitmap back buffer with optional
    /// overscan cropping and 90/180/270-degree clockwise rotation.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void BlitTransformed(
        uint* src,
        uint* dst,
        int srcWidth,
        int cropLeft,
        int cropTop,
        int cropWidth,
        int cropHeight,
        RasterRotation rotation,
        int dstStridePixels)
    {
        uint* cropOrigin = src + (nint)cropTop * srcWidth + cropLeft;

        switch (rotation)
        {
            case RasterRotation.None:
                CopyBgra32((byte*)cropOrigin, dst, cropWidth, cropHeight, srcWidth * sizeof(uint), dstStridePixels);
                break;

            case RasterRotation.Rotate180:
                BlitRotate180(cropOrigin, dst, srcWidth, cropWidth, cropHeight, dstStridePixels);
                break;

            case RasterRotation.Rotate90:
                BlitRotate90Tiled(cropOrigin, dst, srcWidth, cropWidth, cropHeight, dstStridePixels);
                break;

            case RasterRotation.Rotate270:
                BlitRotate270Tiled(cropOrigin, dst, srcWidth, cropWidth, cropHeight, dstStridePixels);
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void BlitRotate180(
        uint* src,
        uint* dst,
        int srcStride,
        int width,
        int height,
        int dstStride)
    {
        for (int y = 0; y < height; y++)
        {
            uint* s = src + (nint)(height - 1 - y) * srcStride + (width - 1);
            uint* d = dst + (nint)y * dstStride;
            int x = 0;

            int unrolledEnd = width - 3;
            for (; x < unrolledEnd; x += 4)
            {
                d[0] = s[0];
                d[1] = s[-1];
                d[2] = s[-2];
                d[3] = s[-3];
                s -= 4;
                d += 4;
            }

            for (; x < width; x++)
            {
                *d++ = *s--;
            }
        }
    }

    /// <summary>
    /// 90-degree clockwise rotation: dst[x, cropHeight - 1 - y] = src[y, x] (tiled for L1 cache locality).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void BlitRotate90Tiled(
        uint* src,
        uint* dst,
        int srcStride,
        int width,
        int height,
        int dstStride)
    {
        int maxRow = height - 1;
        for (int ty = 0; ty < height; ty += TileSize)
        {
            int yEnd = Math.Min(ty + TileSize, height);
            for (int tx = 0; tx < width; tx += TileSize)
            {
                int xEnd = Math.Min(tx + TileSize, width);
                for (int y = ty; y < yEnd; y++)
                {
                    uint* sRow = src + (nint)y * srcStride;
                    int dstX = maxRow - y;
                    for (int x = tx; x < xEnd; x++)
                    {
                        dst[(nint)x * dstStride + dstX] = sRow[x];
                    }
                }
            }
        }
    }

    /// <summary>
    /// 270-degree clockwise (90 CCW) rotation: dst[cropWidth - 1 - x, y] = src[y, x] (tiled for L1 cache locality).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void BlitRotate270Tiled(
        uint* src,
        uint* dst,
        int srcStride,
        int width,
        int height,
        int dstStride)
    {
        int maxCol = width - 1;
        for (int ty = 0; ty < height; ty += TileSize)
        {
            int yEnd = Math.Min(ty + TileSize, height);
            for (int tx = 0; tx < width; tx += TileSize)
            {
                int xEnd = Math.Min(tx + TileSize, width);
                for (int y = ty; y < yEnd; y++)
                {
                    uint* sRow = src + (nint)y * srcStride;
                    for (int x = tx; x < xEnd; x++)
                    {
                        dst[(nint)(maxCol - x) * dstStride + y] = sRow[x];
                    }
                }
            }
        }
    }
}
