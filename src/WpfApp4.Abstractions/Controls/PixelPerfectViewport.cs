using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using WpfApp4.Services;

namespace WpfApp4.Controls;

/// <summary>Computed placement and sampling mode for a <see cref="PixelPerfectViewport"/> child.</summary>
public readonly record struct PixelPerfectLayout(Rect ChildRect, int IntegerFactor, bool UseNearestNeighbor);

/// <summary>
/// Arranges its single child inside the viewport using either 4:3 aspect-preserving sharp bilinear GPU scaling
/// (with smooth high-quality fallback) or exact physical integer scaling (nearest-neighbour, zero uneven pixel distortion).
/// </summary>
public sealed class PixelPerfectViewport : Decorator
{
    private SharpScaleShaderEffect? _sharpEffect;
    private CrtShaderEffect? _crtEffect;
    private ImageBrush? _sharpInput;
    private BitmapSource? _sharpBitmap;
    private UIElement? _effectTarget;

    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(
            nameof(Source),
            typeof(ImageSource),
            typeof(PixelPerfectViewport),
            new FrameworkPropertyMetadata(
                null,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty ScalingModeProperty =
        DependencyProperty.Register(
            nameof(ScalingMode),
            typeof(MonitorScalingMode),
            typeof(PixelPerfectViewport),
            new FrameworkPropertyMetadata(
                MonitorScalingMode.Fit,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty CrtCurvatureProperty =
        DependencyProperty.Register(
            nameof(CrtCurvature),
            typeof(int),
            typeof(PixelPerfectViewport),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty CrtGlowProperty =
        DependencyProperty.Register(
            nameof(CrtGlow),
            typeof(int),
            typeof(PixelPerfectViewport),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsArrange));

    public ImageSource? Source
    {
        get => (ImageSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public MonitorScalingMode ScalingMode
    {
        get => (MonitorScalingMode)GetValue(ScalingModeProperty);
        set => SetValue(ScalingModeProperty, value);
    }

    public int CrtCurvature
    {
        get => (int)GetValue(CrtCurvatureProperty);
        set => SetValue(CrtCurvatureProperty, value);
    }

    public int CrtGlow
    {
        get => (int)GetValue(CrtGlowProperty);
        set => SetValue(CrtGlowProperty, value);
    }

    /// <summary>
    /// Computes the centered child rectangle in DIPs and the bitmap scaling mode for the given container, DPI, and source dimensions.
    /// </summary>
    public static PixelPerfectLayout ComputeLayout(
        double containerDipW,
        double containerDipH,
        double dpiScaleX,
        double dpiScaleY,
        int pixelW,
        int pixelH,
        double sourceDipW,
        double sourceDipH,
        MonitorScalingMode mode)
    {
        if (!double.IsFinite(containerDipW) || !double.IsFinite(containerDipH)
            || containerDipW <= 0 || containerDipH <= 0
            || pixelW <= 0 || pixelH <= 0)
        {
            return default;
        }

        double scaleX = double.IsFinite(dpiScaleX) && dpiScaleX > 0 ? dpiScaleX : 1.0;
        double scaleY = double.IsFinite(dpiScaleY) && dpiScaleY > 0 ? dpiScaleY : 1.0;

        if (mode == MonitorScalingMode.Integer)
        {
            double availPhysW = Math.Floor(containerDipW * scaleX);
            double availPhysH = Math.Floor(containerDipH * scaleY);
            double par = (double.IsFinite(sourceDipW) && double.IsFinite(sourceDipH) && sourceDipW > 0 && sourceDipH > 0)
                ? (sourceDipW / sourceDipH) / ((double)pixelW / pixelH)
                : 1.0;
            int stepX = par >= 1.5 ? (int)Math.Round(par) : 1;
            int stepY = par <= 0.67 ? (int)Math.Round(1.0 / par) : 1;
            int k = (int)Math.Floor(Math.Min(availPhysW / (pixelW * stepX), availPhysH / (pixelH * stepY)));
            if (k >= 1)
            {
                double physW = pixelW * stepX * k;
                double physH = pixelH * stepY * k;
                double offX = Math.Floor((availPhysW - physW) * 0.5);
                double offY = Math.Floor((availPhysH - physH) * 0.5);
                return new PixelPerfectLayout(
                    new Rect(offX / scaleX, offY / scaleY, physW / scaleX, physH / scaleY),
                    k,
                    UseNearestNeighbor: true);
            }
        }

        double targetAspect = (double.IsFinite(sourceDipW) && double.IsFinite(sourceDipH) && sourceDipW > 0 && sourceDipH > 0)
            ? sourceDipW / sourceDipH
            : (double)pixelW / pixelH;
        double containerAspect = containerDipW / containerDipH;
        double fitW;
        double fitH;
        if (containerAspect > targetAspect)
        {
            fitH = containerDipH;
            fitW = fitH * targetAspect;
        }
        else
        {
            fitW = containerDipW;
            fitH = fitW / targetAspect;
        }

        double snappedW = Math.Min(containerDipW, Math.Round(fitW * scaleX) / scaleX);
        double snappedH = Math.Min(containerDipH, Math.Round(fitH * scaleY) / scaleY);
        double snappedX = Math.Max(0, Math.Floor((containerDipW - snappedW) * 0.5 * scaleX) / scaleX);
        double snappedY = Math.Max(0, Math.Floor((containerDipH - snappedH) * 0.5 * scaleY) / scaleY);
        return new PixelPerfectLayout(
            new Rect(snappedX, snappedY, snappedW, snappedH),
            IntegerFactor: 0,
            UseNearestNeighbor: false);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null)
        {
            return double.IsFinite(constraint.Width) && double.IsFinite(constraint.Height)
                ? constraint
                : default;
        }

        if (double.IsFinite(constraint.Width) && double.IsFinite(constraint.Height))
        {
            if (Source is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } bmp)
            {
                DpiScale dpi = VisualTreeHelper.GetDpi(this);
                PixelPerfectLayout layout = ComputeLayout(
                    constraint.Width,
                    constraint.Height,
                    dpi.DpiScaleX,
                    dpi.DpiScaleY,
                    bmp.PixelWidth,
                    bmp.PixelHeight,
                    bmp.Width,
                    bmp.Height,
                    ScalingMode);
                Child.Measure(layout.ChildRect.Size);
            }
            else
            {
                Child.Measure(constraint);
            }

            return constraint;
        }

        Child.Measure(constraint);
        return Child.DesiredSize;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        if (Child is null)
        {
            return arrangeSize;
        }

        if (Source is not BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } bmp)
        {
            ClearShaderEffect();
            Child.Arrange(new Rect(arrangeSize));
            return arrangeSize;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        PixelPerfectLayout layout = ComputeLayout(
            arrangeSize.Width,
            arrangeSize.Height,
            dpi.DpiScaleX,
            dpi.DpiScaleY,
            bmp.PixelWidth,
            bmp.PixelHeight,
            bmp.Width,
            bmp.Height,
            ScalingMode);

        Image? targetImage = FindTargetImage(Child);
        if (!layout.UseNearestNeighbor
            && (CrtCurvature > 0 || CrtGlow > 0)
            && CrtShaderEffect.IsAvailable
            && targetImage is not null
            && layout.ChildRect.Width > 0
            && layout.ChildRect.Height > 0)
        {
            _crtEffect ??= new CrtShaderEffect();
            ImageBrush input = EnsureShaderInput(bmp);
            if (!ReferenceEquals(_crtEffect.Input, input))
            {
                _crtEffect.Input = input;
            }

            _crtEffect.Dest = new Point4D(0, 0, 1, 1);
            _crtEffect.Texture = new Point4D(
                bmp.PixelWidth,
                bmp.PixelHeight,
                layout.ChildRect.Width * dpi.DpiScaleX / bmp.PixelWidth,
                layout.ChildRect.Height * dpi.DpiScaleY / bmp.PixelHeight);

            double curvNorm = Math.Clamp(CrtCurvature, 0, 100) / 100.0;
            double curv = curvNorm * 0.16;
            double glow = Math.Clamp(CrtGlow, 0, 100) / 100.0;
            double glass = Math.Max(curvNorm * 0.35, glow * 0.20);
            _crtEffect.Scanlines = new Point4D(0, 1, glow, glass);
            _crtEffect.Look = new Point4D(curv, 1.0, 0.0, 1.0);

            ApplyShaderEffect(targetImage, _crtEffect);
        }
        else if (!layout.UseNearestNeighbor
            && SharpScaleShaderEffect.IsAvailable
            && targetImage is not null
            && layout.ChildRect.Width > 0
            && layout.ChildRect.Height > 0)
        {
            _sharpEffect ??= new SharpScaleShaderEffect();
            ImageBrush input = EnsureShaderInput(bmp);
            if (!ReferenceEquals(_sharpEffect.Input, input))
            {
                _sharpEffect.Input = input;
            }

            _sharpEffect.Dest = new Point4D(0, 0, 1, 1);
            _sharpEffect.Texture = new Point4D(
                bmp.PixelWidth,
                bmp.PixelHeight,
                layout.ChildRect.Width * dpi.DpiScaleX / bmp.PixelWidth,
                layout.ChildRect.Height * dpi.DpiScaleY / bmp.PixelHeight);
            _sharpEffect.Scanlines = new Point4D(0, 1, 0, 0);

            ApplyShaderEffect(targetImage, _sharpEffect);
        }
        else
        {
            ClearShaderEffect();
            RenderOptions.SetBitmapScalingMode(
                Child,
                layout.UseNearestNeighbor ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        }

        Child.Arrange(layout.ChildRect);
        return arrangeSize;
    }

    private ImageBrush EnsureShaderInput(BitmapSource bmp)
    {
        if (!ReferenceEquals(_sharpBitmap, bmp) || _sharpInput is null)
        {
            _sharpBitmap = bmp;
            _sharpInput = new ImageBrush(bmp) { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(_sharpInput, BitmapScalingMode.NearestNeighbor);
        }

        return _sharpInput;
    }

    private void ApplyShaderEffect(Image targetImage, System.Windows.Media.Effects.ShaderEffect effect)
    {
        if (!ReferenceEquals(_effectTarget, targetImage))
        {
            ClearShaderEffect();
            _effectTarget = targetImage;
        }

        if (!ReferenceEquals(targetImage.Effect, effect))
        {
            targetImage.Effect = effect;
        }
    }

    private void ClearShaderEffect()
    {
        if (_effectTarget is not null
            && (ReferenceEquals(_effectTarget.Effect, _sharpEffect) || ReferenceEquals(_effectTarget.Effect, _crtEffect)))
        {
            _effectTarget.Effect = null;
        }

        _effectTarget = null;
    }

    private static Image? FindTargetImage(UIElement? element)
    {
        if (element is Image image)
        {
            return image;
        }

        if (element is Panel panel)
        {
            UIElementCollection children = panel.Children;
            for (int i = 0; i < children.Count; i++)
            {
                if (children[i] is Image childImage)
                {
                    return childImage;
                }
            }
        }

        return null;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateMeasure();
        InvalidateArrange();
    }
}
