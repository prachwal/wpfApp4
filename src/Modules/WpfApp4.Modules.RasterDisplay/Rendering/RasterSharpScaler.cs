using System.Runtime.CompilerServices;

namespace WpfApp4.Modules.RasterDisplay.Rendering;

/// <summary>
/// Sharp bilinear scaling of a BGRA32 frame to an arbitrary destination size, on the CPU. Each destination pixel takes
/// the source texel it falls in; only the pixels at a texel seam blend the two neighbours. The blend weight is the
/// sharp bilinear ramp <c>clamp((f - 0.5) * scale + 0.5)</c> (ported from SharpScale.fx in the wpf-app reference), so a
/// seam covers one destination pixel instead of a whole texel. Lookup tables are per axis and reused between frames.
/// </summary>
internal sealed unsafe class RasterSharpScaler
{
    private int _lastDstW = -1;
    private int _lastSrcW = -1;
    private int _lastDstH = -1;
    private int _lastSrcH = -1;

    // Per destination column (x) and row (y): the two source texels and the weight of the second one (0..256).
    private int[] _x0 = [];
    private int[] _x1 = [];
    private int[] _xw = [];
    private int[] _y0 = [];
    private int[] _y1 = [];
    private int[] _yw = [];

    /// <summary>Scales <paramref name="src"/> (srcW x srcH, tightly packed) into <paramref name="dst"/> (dstW x dstH, stride in pixels).</summary>
    // perf-todo: scalar, about one tap per channel on seam pixels and a copy elsewhere; measure at 1920x1080 before
    // relying on it. Vector128 over four destination pixels is the upgrade path.
    public void Scale(uint* src, int srcW, int srcH, uint* dst, int dstW, int dstH, int dstStride)
    {
        if (dstW <= 0 || dstH <= 0 || srcW <= 0 || srcH <= 0)
        {
            return;
        }

        BuildTablesIfChanged(srcW, srcH, dstW, dstH);

        for (int y = 0; y < dstH; y++)
        {
            uint* row0 = src + (nint)_y0[y] * srcW;
            uint* row1 = src + (nint)_y1[y] * srcW;
            int wy = _yw[y];
            uint* outRow = dst + (nint)y * dstStride;

            for (int x = 0; x < dstW; x++)
            {
                int x0 = _x0[x];
                int x1 = _x1[x];
                int wx = _xw[x];
                if (wx == 0 && wy == 0)
                {
                    outRow[x] = row0[x0];
                    continue;
                }

                uint top = Blend(row0[x0], row0[x1], wx);
                uint bottom = Blend(row1[x0], row1[x1], wx);
                outRow[x] = 0xFF000000u | Blend(top, bottom, wy);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Blend(uint p, uint q, int w)
    {
        int iw = 256 - w;
        int b = (int)((p & 0xFF) * iw + (q & 0xFF) * w) >> 8;
        int g = (int)(((p >> 8) & 0xFF) * iw + ((q >> 8) & 0xFF) * w) >> 8;
        int r = (int)(((p >> 16) & 0xFF) * iw + ((q >> 16) & 0xFF) * w) >> 8;
        return ((uint)r << 16) | ((uint)g << 8) | (uint)b;
    }

    private void BuildTablesIfChanged(int srcW, int srcH, int dstW, int dstH)
    {
        if (srcW != _lastSrcW || dstW != _lastDstW)
        {
            _x0 = new int[dstW];
            _x1 = new int[dstW];
            _xw = new int[dstW];
            BuildAxis(srcW, dstW, _x0, _x1, _xw);
            _lastSrcW = srcW;
            _lastDstW = dstW;
        }

        if (srcH != _lastSrcH || dstH != _lastDstH)
        {
            _y0 = new int[dstH];
            _y1 = new int[dstH];
            _yw = new int[dstH];
            BuildAxis(srcH, dstH, _y0, _y1, _yw);
            _lastSrcH = srcH;
            _lastDstH = dstH;
        }
    }

    private static void BuildAxis(int srcLen, int dstLen, int[] first, int[] second, int[] weight)
    {
        double scale = (double)dstLen / srcLen; // destination pixels per source texel
        for (int d = 0; d < dstLen; d++)
        {
            double p = (d + 0.5) / scale - 0.5; // texel-centre coordinate of this destination pixel
            int i = (int)Math.Floor(p);
            double f = p - i;
            double t = Math.Clamp((f - 0.5) * scale + 0.5, 0.0, 1.0);
            first[d] = Math.Clamp(i, 0, srcLen - 1);
            second[d] = Math.Clamp(i + 1, 0, srcLen - 1);
            weight[d] = (int)Math.Round(t * 256.0);
        }
    }
}
