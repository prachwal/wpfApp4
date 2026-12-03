using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.RasterDisplay;
using WpfApp4.Services;

namespace WpfApp4.Modules.RasterDisplay.Controls;

/// <summary>
/// High-performance WPF viewport control for real-time raster display presentation.
/// Renders directly via a reused <see cref="WriteableBitmap"/> (Bgr32) synchronized to
/// <see cref="CompositionTarget.Rendering"/> with zero per-frame managed allocations.
/// Sharp bilinear draws the bitmap at device size (CPU scaling); the other filters let WPF scale it.
/// With the shader renderer (see <see cref="RasterRendererSelector"/>) the raw frame goes to a pixel shader instead,
/// which does the sharp-bilinear and CRT look on the GPU; the element's Effect replaces its drawing.
/// </summary>
public sealed unsafe class RasterDisplayViewport : FrameworkElement
{
    private static readonly Brush BackgroundBrush = CreateFrozenBlackBrush();

    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.Register(
        nameof(Surface),
        typeof(IRasterDisplaySurface),
        typeof(RasterDisplayViewport),
        new PropertyMetadata(null, OnSurfaceChanged));

    private readonly RasterSharpScaler _sharpScaler = new();
    private TripleBufferedRasterSurface? _tripleSurface;
    private WriteableBitmap? _bitmap;
    private uint[] _sourceScratch = [];
    private int _bitmapWidth;
    private int _bitmapHeight;
    private int _lastGeneration;
    private RasterViewportRect _viewportRect;
    private Rect _drawRect;
    private bool _isRenderingHooked;
    private bool _needsFullBlit = true;

    // Shader renderer: the raw frame (not scaled) is the shader input; the effects are created on first use.
    private bool _useShader;
    private WriteableBitmap? _rawBitmap;
    private ImageBrush? _shaderInput;
    private RasterShaderEffect? _sharpEffect;
    private RasterShaderEffect? _crtEffect;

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
        // Sharp bilinear and nearest neighbour both give WPF a bitmap of the drawn size or a whole-pixel scale.
        BitmapScalingMode scalingMode = config.FilterMode == RasterFilterMode.Linear
            ? BitmapScalingMode.Linear
            : BitmapScalingMode.NearestNeighbor;

        if (RenderOptions.GetBitmapScalingMode(this) != scalingMode)
        {
            RenderOptions.SetBitmapScalingMode(this, scalingMode);
        }

        _needsFullBlit = true;
        ApplyRendererChoice(config);
        RecomputeViewportRect(ActualWidth, ActualHeight, config);
        InvalidateVisual();
    }

    private void ApplyRendererChoice(RasterDisplayConfig config)
    {
        RasterRendererSelection selection = RasterRendererSelector.Resolve(
            config.Renderer,
            config.FilterMode,
            config.CrtStrength,
            RasterShaderProbe.Current);
        _useShader = selection.Mode == RasterRendererMode.Shader;

        if (!_useShader)
        {
            if (Effect is not null)
            {
                Effect = null;
            }

            return;
        }

        RasterShaderEffect effect = config.CrtStrength > 0
            ? _crtEffect ??= new RasterShaderEffect(RasterShaderProbe.CrtResource)
            : _sharpEffect ??= new RasterShaderEffect(RasterShaderProbe.SharpScaleResource);
        if (_shaderInput is not null)
        {
            effect.Input = _shaderInput;
        }

        if (!ReferenceEquals(Effect, effect))
        {
            Effect = effect;
        }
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

        if (_useShader)
        {
            // The pixel shader replaces this output; it only needs some content to run on.
            drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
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

        if (_useShader)
        {
            ComposeShaderFrame(surface, srcPixels, config, outW, outH, generation);
            return;
        }

        bool sharp = config.FilterMode == RasterFilterMode.SharpBilinear && _drawRect.Width > 0.0 && _drawRect.Height > 0.0;
        int dstW = outW;
        int dstH = outH;
        if (sharp)
        {
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            dstW = Math.Max(1, (int)Math.Round(_drawRect.Width * dpi.DpiScaleX));
            dstH = Math.Max(1, (int)Math.Round(_drawRect.Height * dpi.DpiScaleY));
        }

        bool recreated = EnsureBitmap(dstW, dstH);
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

            if (sharp)
            {
                ComposeSharp(srcPixels, config, dstPtr, dstStridePixels, outW, outH, dstW, dstH);
            }
            else
            {
                ComposeDirect(srcPixels, config, dstPtr, dstStridePixels, outW, outH);
            }

            bitmap.AddDirtyRect(new Int32Rect(0, 0, dstW, dstH));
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

    // perf-todo: shader path copies the frame once per presented frame (BlitTransformed + monitor phosphor on the CPU,
    // then WPF uploads it). Not measured in the app yet; the GPU work itself is the pixel shader.
    private void ComposeShaderFrame(
        TripleBufferedRasterSurface surface,
        uint* srcPixels,
        RasterDisplayConfig config,
        int outW,
        int outH,
        int generation)
    {
        bool recreated = EnsureRawBitmap(outW, outH);
        if (generation != _lastGeneration || recreated)
        {
            _lastGeneration = generation;
            RecomputeViewportRect(ActualWidth, ActualHeight, config);
        }

        WriteableBitmap bitmap = _rawBitmap!;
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

        surface.RecordPresentation(Stopwatch.GetTimestamp() - blitStart);
        _needsFullBlit = false;

        if (recreated)
        {
            InvalidateVisual();
        }
    }

    private bool EnsureRawBitmap(int width, int height)
    {
        if (_rawBitmap is not null && _rawBitmap.PixelWidth == width && _rawBitmap.PixelHeight == height)
        {
            return false;
        }

        _rawBitmap = new WriteableBitmap(width, height, 96.0, 96.0, PixelFormats.Bgr32, null);
        _shaderInput = new ImageBrush(_rawBitmap);
        RenderOptions.SetBitmapScalingMode(_shaderInput, BitmapScalingMode.NearestNeighbor);
        if (_sharpEffect is not null)
        {
            _sharpEffect.Input = _shaderInput;
        }

        if (_crtEffect is not null)
        {
            _crtEffect.Input = _shaderInput;
        }

        return true;
    }

    // Places the picture for the shader: Dest is the picture rectangle in element UV, the input brush covers that
    // rectangle, and Texture gives the frame size and the display pixels per texel. CRT values follow CrtStrength.
    private void UpdateShaderGeometry(double containerWidth, double containerHeight, RasterDisplayConfig config)
    {
        if (_drawRect.Width <= 0.0 || _drawRect.Height <= 0.0 || containerWidth <= 0.0 || containerHeight <= 0.0)
        {
            return;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        Rect dest = new(
            _drawRect.X / containerWidth,
            _drawRect.Y / containerHeight,
            _drawRect.Width / containerWidth,
            _drawRect.Height / containerHeight);
        Point4D dest4 = new(dest.X, dest.Y, dest.Width, dest.Height);
        Point4D texture = new(
            config.OutputWidth,
            config.OutputHeight,
            _drawRect.Width * dpi.DpiScaleX / config.OutputWidth,
            _drawRect.Height * dpi.DpiScaleY / config.OutputHeight);

        if (_shaderInput is not null)
        {
            _shaderInput.Viewport = dest;
        }

        if (_sharpEffect is not null)
        {
            _sharpEffect.Dest = dest4;
            _sharpEffect.Texture = texture;
            _sharpEffect.Scanlines = new Point4D(0, 1, 0, 0);
        }

        if (_crtEffect is not null)
        {
            // Managed CRT look in shader terms: scanlines darken the odd rows by up to half, colour bleed and
            // saturation neutral, no curvature, bloom, glass or vignette (the managed look has none of them).
            double k = config.CrtStrength / (double)RasterDisplayConfig.MaxCrtStrength;
            _crtEffect.Dest = dest4;
            _crtEffect.Texture = texture;
            _crtEffect.Scanlines = new Point4D(0.5 * k, 2, 0, 0);
            _crtEffect.Look = new Point4D(0, 1, k, CrtColorFilter.NeutralSaturation / 100.0);
        }
    }

    // perf-todo: CRT look and phosphor are per-pixel passes that run only when switched on (CrtStrength > 0, a monochrome
    // monitor); off, they cost one comparison each. Not measured in the app yet (no benchmark run for this change).
    private static void ComposeDirect(uint* srcPixels, RasterDisplayConfig config, uint* dstPtr, int dstStridePixels, int outW, int outH)
    {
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

        // The CRT look needs a contiguous destination (WPF gives Bgr32 rows of exactly width pixels).
        if (config.CrtStrength > 0 && dstStridePixels == outW)
        {
            RasterCrtEffect.Apply(new Span<uint>(dstPtr, outW * outH), outW, outH, config.CrtStrength);
        }

        if (config.MonitorMode != RasterMonitorMode.Color)
        {
            PixelBlitter.ApplyMonitorPhosphor(dstPtr, outW, outH, dstStridePixels, config.MonitorMode);
        }
    }

    private void ComposeSharp(
        uint* srcPixels,
        RasterDisplayConfig config,
        uint* dstPtr,
        int dstStridePixels,
        int outW,
        int outH,
        int dstW,
        int dstH)
    {
        int count = outW * outH;
        if (_sourceScratch.Length < count)
        {
            _sourceScratch = GC.AllocateUninitializedArray<uint>(count);
        }

        fixed (uint* scratch = _sourceScratch)
        {
            PixelBlitter.BlitTransformed(
                srcPixels,
                scratch,
                config.Width,
                config.CropLeft,
                config.CropTop,
                config.VisibleWidth,
                config.VisibleHeight,
                config.Rotation,
                outW);

            RasterCrtEffect.Apply(new Span<uint>(scratch, count), outW, outH, config.CrtStrength);
            _sharpScaler.Scale(scratch, outW, outH, dstPtr, dstW, dstH, dstStridePixels);
        }

        if (config.MonitorMode != RasterMonitorMode.Color)
        {
            PixelBlitter.ApplyMonitorPhosphor(dstPtr, dstW, dstH, dstStridePixels, config.MonitorMode);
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

        if (_useShader)
        {
            UpdateShaderGeometry(containerWidth, containerHeight, config);
        }
    }

    private static SolidColorBrush CreateFrozenBlackBrush()
    {
        SolidColorBrush brush = new(Colors.Black);
        brush.Freeze();
        return brush;
    }
}
