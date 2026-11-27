using System.Runtime.CompilerServices;
using WpfApp4.RasterDisplay;

namespace WpfApp4.Modules.RasterDisplay.Rendering;

/// <summary>
/// Zero-allocation viewport geometry calculator supporting variable pixel aspect ratio (PAR),
/// overscan cropping, 90-degree rotations, integer scaling, fit, and stretch modes.
/// </summary>
[SkipLocalsInit]
internal static class RasterGeometryCalculator
{
    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    public static RasterViewportRect ComputeViewport(
        double containerWidth,
        double containerHeight,
        RasterDisplayConfig config)
    {
        if (containerWidth <= 0.0 || containerHeight <= 0.0 || !double.IsFinite(containerWidth) || !double.IsFinite(containerHeight))
        {
            return default;
        }

        int outW = config.OutputWidth;
        int outH = config.OutputHeight;
        if (outW <= 0 || outH <= 0)
        {
            return default;
        }

        if (config.ScalingMode == RasterScalingMode.Stretch)
        {
            return new RasterViewportRect(
                0.0,
                0.0,
                containerWidth,
                containerHeight,
                containerWidth / outW,
                containerHeight / outH);
        }

        bool quarterTurn = config.IsQuarterTurn;
        double effParX = quarterTurn ? config.PixelAspectY : config.PixelAspectX;
        double effParY = quarterTurn ? config.PixelAspectX : config.PixelAspectY;
        double par = effParX / effParY;

        if (config.ScalingMode == RasterScalingMode.IntegerScale)
        {
            double baseW = par >= 1.0 ? outW * par : outW;
            double baseH = par >= 1.0 ? outH : outH / par;

            double maxScale = Math.Min(containerWidth / baseW, containerHeight / baseH);
            int intFactor = (int)Math.Floor(maxScale);

            if (intFactor >= 1)
            {
                double targetW = baseW * intFactor;
                double targetH = baseH * intFactor;
                double offsetX = (containerWidth - targetW) * 0.5;
                double offsetY = (containerHeight - targetH) * 0.5;
                return new RasterViewportRect(
                    offsetX,
                    offsetY,
                    targetW,
                    targetH,
                    targetW / outW,
                    targetH / outH);
            }
        }

        // Fit mode (also fallback when IntegerScale cannot fit even 1x)
        double dar = (outW * effParX) / (outH * effParY);
        double containerAspect = containerWidth / containerHeight;

        double fitW;
        double fitH;
        if (containerAspect > dar)
        {
            fitH = containerHeight;
            fitW = fitH * dar;
        }
        else
        {
            fitW = containerWidth;
            fitH = fitW / dar;
        }

        double x = (containerWidth - fitW) * 0.5;
        double y = (containerHeight - fitH) * 0.5;

        return new RasterViewportRect(
            x,
            y,
            fitW,
            fitH,
            fitW / outW,
            fitH / outH);
    }
}
