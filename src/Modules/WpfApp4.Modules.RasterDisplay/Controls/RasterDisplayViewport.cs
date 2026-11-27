using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.RasterDisplay;

namespace WpfApp4.Modules.RasterDisplay.Controls;

/// <summary>
/// High-performance WPF viewport control for real-time raster display presentation.
/// Renders directly via a reused <see cref="WriteableBitmap"/> (Bgr32) synchronized to
/// <see cref="CompositionTarget.Rendering"/> with zero per-frame managed allocations.
/// </summary>
public sealed unsafe class RasterDisplayViewport : FrameworkElement
{
    private static readonly Brush BackgroundBrush = CreateFrozenBlackBrush();

    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.Register(
        nameof(Surface),
        typeof(IRasterDisplaySurface),
        typeof(RasterDisplayViewport),
        new PropertyMetadata(null, OnSurfaceChanged));

    private TripleBufferedRasterSurface? _tripleSurface;
    private WriteableBitmap? _bitmap;
    private int _bitmapWidth;
    private int _bitmapHeight;
    private int _lastGeneration;
    private RasterViewportRect _viewportRect;
    private Rect _drawRect;
    private bool _isRenderingHooked;
    private bool _needsFullBlit = true;

    public RasterDisplayViewport()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        ClipToBounds = true;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
    }

    public IRasterDisplaySurface? Surface
    {
        get => (IRasterDisplaySurface?)GetValue(SurfaceProperty);
        set => SetValue(SurfaceProperty, value);
    }

    private static void OnSurfaceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        RasterDisplayViewport control = (RasterDisplayViewport)d;

        if (e.OldValue is IRasterDisplaySurface oldSurface)
        {
            oldSurface.ConfigChanged -= control.OnSurfaceConfigChanged;
        }

        control._tripleSurface = e.NewValue as TripleBufferedRasterSurface;
        control._needsFullBlit = true;
        control._lastGeneration = 0;

        if (e.NewValue is IRasterDisplaySurface newSurface)
        {
            newSurface.ConfigChanged += control.OnSurfaceConfigChanged;
            control.ApplyConfigVisuals(newSurface.Config);
        }

        control.UpdateRenderingHook();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Surface is { } surface)
        {
            ApplyConfigVisuals(surface.Config);
        }

        _needsFullBlit = true;
        UpdateRenderingHook();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        UnhookRendering();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateRenderingHook();
    }

    private void OnSurfaceConfigChanged(object? sender, RasterDisplayConfig config)
    {
        if (Dispatcher.CheckAccess())
        {
            ApplyConfigVisuals(config);
        }
        else
        {
            Dispatcher.BeginInvoke(() => ApplyConfigVisuals(config));
        }
    }

    private void ApplyConfigVisuals(RasterDisplayConfig config)
    {
        BitmapScalingMode scalingMode = config.FilterMode == RasterFilterMode.NearestNeighbor
            ? BitmapScalingMode.NearestNeighbor
            : BitmapScalingMode.Linear;

        if (RenderOptions.GetBitmapScalingMode(this) != scalingMode)
        {
            RenderOptions.SetBitmapScalingMode(this, scalingMode);
        }

        _needsFullBlit = true;
        RecomputeViewportRect(ActualWidth, ActualHeight, config);
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);

        if (Surface is { } surface)
        {
            RecomputeViewportRect(sizeInfo.NewSize.Width, sizeInfo.NewSize.Height, surface.Config);
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);

        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0.0 || h <= 0.0)
        {
            return;
        }

        drawingContext.DrawRectangle(BackgroundBrush, null, new Rect(0.0, 0.0, w, h));

        if (_bitmap is not null && _drawRect.Width > 0.0 && _drawRect.Height > 0.0)
        {
            drawingContext.DrawImage(_bitmap, _drawRect);
        }
    }

    private void UpdateRenderingHook()
    {
        bool shouldHook = IsLoaded && IsVisible && _tripleSurface is not null;
        if (shouldHook && !_isRenderingHooked)
        {
            CompositionTarget.Rendering += OnCompositionTargetRendering;
            _isRenderingHooked = true;
        }
        else if (!shouldHook && _isRenderingHooked)
        {
            UnhookRendering();
        }
    }

    private void UnhookRendering()
    {
        if (_isRenderingHooked)
        {
            CompositionTarget.Rendering -= OnCompositionTargetRendering;
            _isRenderingHooked = false;
        }
    }

    private void OnCompositionTargetRendering(object? sender, EventArgs e)
    {
        TripleBufferedRasterSurface? surface = _tripleSurface;
        if (surface is null)
        {
            return;
        }

        if (!surface.TryAcquireReadFrame(_needsFullBlit, out uint* srcPixels, out RasterDisplayConfig config, out int generation))
        {
            return;
        }

        int outW = config.OutputWidth;
        int outH = config.OutputHeight;
        if (outW <= 0 || outH <= 0)
        {
            return;
        }

        bool recreated = EnsureBitmap(outW, outH);
        if (generation != _lastGeneration || recreated)
        {
            _lastGeneration = generation;
            RecomputeViewportRect(ActualWidth, ActualHeight, config);
        }

        WriteableBitmap bitmap = _bitmap!;
        long blitStart = Stopwatch.GetTimestamp();

        bitmap.Lock();
        try
        {
            uint* dstPtr = (uint*)bitmap.BackBuffer;
            int dstStridePixels = bitmap.BackBufferStride >> 2;

            PixelBlitter.BlitTransformed(
                srcPixels,
                dstPtr,
                config.Width,
                config.CropLeft,
                config.CropTop,
                config.VisibleWidth,
                config.VisibleHeight,
                config.Rotation,
                dstStridePixels);

            if (config.MonitorMode != RasterMonitorMode.Color)
            {
                PixelBlitter.ApplyMonitorPhosphor(dstPtr, outW, outH, dstStridePixels, config.MonitorMode);
            }

            bitmap.AddDirtyRect(new Int32Rect(0, 0, outW, outH));
        }
        finally
        {
            bitmap.Unlock();
        }

        long blitElapsed = Stopwatch.GetTimestamp() - blitStart;
        surface.RecordPresentation(blitElapsed);

        _needsFullBlit = false;

        if (recreated)
        {
            InvalidateVisual();
        }
    }

    private bool EnsureBitmap(int width, int height)
    {
        if (_bitmap is not null && _bitmapWidth == width && _bitmapHeight == height)
        {
            return false;
        }

        _bitmap = new WriteableBitmap(width, height, 96.0, 96.0, PixelFormats.Bgr32, null);
        _bitmapWidth = width;
        _bitmapHeight = height;
        return true;
    }

    private void RecomputeViewportRect(double containerWidth, double containerHeight, RasterDisplayConfig config)
    {
        _viewportRect = RasterGeometryCalculator.ComputeViewport(containerWidth, containerHeight, config);
        _drawRect = new Rect(_viewportRect.X, _viewportRect.Y, _viewportRect.Width, _viewportRect.Height);
    }

    private static SolidColorBrush CreateFrozenBlackBrush()
    {
        SolidColorBrush brush = new(Colors.Black);
        brush.Freeze();
        return brush;
    }
}
