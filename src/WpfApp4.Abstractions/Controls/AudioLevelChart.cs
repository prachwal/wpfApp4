using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace WpfApp4.Controls;

/// <summary>
/// Lightweight scrolling decibel (dBFS) input audio level chart with grid lines,
/// level-colored bars/segments, crisp polyline trace, and a subtle peak-hold indicator.
/// </summary>
public sealed class AudioLevelChart : FrameworkElement
{
    private const double LeftGutter = 34.0;
    private const double TopPadding = 6.0;
    private const double BottomPadding = 6.0;
    private const double AmberThresholdDb = -12.0;
    private const double RedThresholdDb = -3.0;

    private static readonly Typeface AxisTypeface = new(
        new FontFamily("Consolas"),
        FontStyles.Normal,
        FontWeights.Normal,
        FontStretches.Normal);

    private static readonly (double Db, string Label)[] GridLevels =
    [
        (0.0, "0 dB"),
        (-12.0, "-12"),
        (-24.0, "-24"),
        (-48.0, "-48"),
        (-60.0, "-60")
    ];

    private static readonly Brush GreenBarBrush = CreateFrozenBrush(Color.FromArgb(0xB8, 0x22, 0xC5, 0x5E));
    private static readonly Brush AmberBarBrush = CreateFrozenBrush(Color.FromArgb(0xC8, 0xF5, 0x9E, 0x0B));
    private static readonly Brush RedBarBrush = CreateFrozenBrush(Color.FromArgb(0xD8, 0xEF, 0x44, 0x44));

    private static readonly Pen GreenLinePen = CreateFrozenPen(Color.FromRgb(0x22, 0xC5, 0x5E), 1.5);
    private static readonly Pen AmberLinePen = CreateFrozenPen(Color.FromRgb(0xF5, 0x9E, 0x0B), 1.5);
    private static readonly Pen RedLinePen = CreateFrozenPen(Color.FromRgb(0xEF, 0x44, 0x44), 1.5);

    private static readonly Pen PeakGreenPen = CreateFrozenPen(Color.FromArgb(0xCC, 0x22, 0xC5, 0x5E), 1.0, DashStyles.Dash);
    private static readonly Pen PeakAmberPen = CreateFrozenPen(Color.FromArgb(0xCC, 0xF5, 0x9E, 0x0B), 1.0, DashStyles.Dash);
    private static readonly Pen PeakRedPen = CreateFrozenPen(Color.FromArgb(0xCC, 0xEF, 0x44, 0x44), 1.0, DashStyles.Dash);

    private static readonly Brush DefaultGridBrush = CreateFrozenBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80));
    private static readonly Pen DefaultGridPen = CreateFrozenPen(DefaultGridBrush, 1.0);
    private static readonly Brush DefaultTextBrush = CreateFrozenBrush(Color.FromArgb(0xCC, 0x88, 0x88, 0x88));

    private Brush? _cachedGridBrush;
    private Pen? _cachedGridPen;
    private Brush? _cachedLineBrush;
    private Pen? _cachedLinePen;

    public static readonly DependencyProperty SamplesProperty =
        DependencyProperty.Register(
            nameof(Samples),
            typeof(IReadOnlyList<double>),
            typeof(AudioLevelChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MinDbProperty =
        DependencyProperty.Register(
            nameof(MinDb),
            typeof(double),
            typeof(AudioLevelChart),
            new FrameworkPropertyMetadata(-60.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaxDbProperty =
        DependencyProperty.Register(
            nameof(MaxDb),
            typeof(double),
            typeof(AudioLevelChart),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PeakDbProperty =
        DependencyProperty.Register(
            nameof(PeakDb),
            typeof(double),
            typeof(AudioLevelChart),
            new FrameworkPropertyMetadata(-60.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineBrushProperty =
        DependencyProperty.Register(
            nameof(LineBrush),
            typeof(Brush),
            typeof(AudioLevelChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty =
        DependencyProperty.Register(
            nameof(GridBrush),
            typeof(Brush),
            typeof(AudioLevelChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TextBrushProperty =
        DependencyProperty.Register(
            nameof(TextBrush),
            typeof(Brush),
            typeof(AudioLevelChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Samples
    {
        get => (IReadOnlyList<double>?)GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    public double MinDb
    {
        get => (double)GetValue(MinDbProperty);
        set => SetValue(MinDbProperty, value);
    }

    public double MaxDb
    {
        get => (double)GetValue(MaxDbProperty);
        set => SetValue(MaxDbProperty, value);
    }

    public double PeakDb
    {
        get => (double)GetValue(PeakDbProperty);
        set => SetValue(PeakDbProperty, value);
    }

    public Brush? LineBrush
    {
        get => (Brush?)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public Brush? GridBrush
    {
        get => (Brush?)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public Brush? TextBrush
    {
        get => (Brush?)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);

        double width = ActualWidth;
        double height = ActualHeight;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            return;
        }

        double minDb = MinDb;
        double maxDb = MaxDb;
        if (!double.IsFinite(minDb) || !double.IsFinite(maxDb) || maxDb <= minDb)
        {
            minDb = -60.0;
            maxDb = 0.0;
        }

        double plotLeft = Math.Min(LeftGutter, width);
        double plotWidth = Math.Max(0.0, width - plotLeft);
        double plotHeight = Math.Max(1.0, height - TopPadding - BottomPadding);

        drawingContext.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
        try
        {
            DrawGridAndLabels(drawingContext, width, height, plotLeft, plotHeight, minDb, maxDb);

            if (plotWidth > 0)
            {
                DrawSamples(drawingContext, plotLeft, plotWidth, plotHeight, minDb, maxDb);
                DrawPeakHold(drawingContext, width, plotLeft, plotHeight, minDb, maxDb);
            }
        }
        finally
        {
            drawingContext.Pop();
        }
    }

    private void DrawGridAndLabels(
        DrawingContext dc,
        double width,
        double height,
        double plotLeft,
        double plotHeight,
        double minDb,
        double maxDb)
    {
        Pen gridPen = ResolveGridPen();
        Brush textBrush = TextBrush ?? DefaultTextBrush;
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        foreach ((double db, string label) in GridLevels)
        {
            if (db < minDb - 0.01 || db > maxDb + 0.01)
            {
                continue;
            }

            double y = Math.Round(MapDbToY(db, minDb, maxDb, plotHeight)) + 0.5;
            if (plotLeft < width)
            {
                dc.DrawLine(gridPen, new Point(plotLeft, y), new Point(width, y));
            }

            FormattedText text = new(
                label,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                AxisTypeface,
                10.0,
                textBrush,
                pixelsPerDip);

            double textX = Math.Max(0.0, plotLeft - 4.0 - text.Width);
            double textY = Math.Clamp(y - (text.Height * 0.5), 0.0, Math.Max(0.0, height - text.Height));
            dc.DrawText(text, new Point(textX, textY));
        }
    }

    private void DrawSamples(
        DrawingContext dc,
        double plotLeft,
        double plotWidth,
        double plotHeight,
        double minDb,
        double maxDb)
    {
        if (Samples is not { Count: > 0 } samples)
        {
            return;
        }

        int count = samples.Count;
        double stepX = plotWidth / count;
        double barWidth = Math.Max(1.0, stepX - 1.0);
        double baselineY = TopPadding + plotHeight;
        Pen? customLinePen = ResolveCustomLinePen();

        double prevX = 0.0;
        double prevY = baselineY;
        double prevDb = minDb;

        for (int i = 0; i < count; i++)
        {
            double rawDb = samples[i];
            double db = double.IsFinite(rawDb) ? Math.Clamp(rawDb, minDb, maxDb) : minDb;
            double y = MapDbToY(db, minDb, maxDb, plotHeight);
            double barX = plotLeft + (i * stepX);
            double barHeight = Math.Max(0.0, baselineY - y);

            if (barHeight > 0.5)
            {
                dc.DrawRectangle(GetBarBrush(db), null, new Rect(barX, y, barWidth, barHeight));
            }

            double centerX = plotLeft + ((i + 0.5) * stepX);
            if (i == 0)
            {
                if (count == 1)
                {
                    Pen pen = customLinePen ?? GetLinePen(db);
                    dc.DrawLine(pen, new Point(barX, y), new Point(barX + barWidth, y));
                }
            }
            else
            {
                double segmentDb = Math.Max(prevDb, db);
                Pen pen = customLinePen ?? GetLinePen(segmentDb);
                dc.DrawLine(pen, new Point(prevX, prevY), new Point(centerX, y));
            }

            prevX = centerX;
            prevY = y;
            prevDb = db;
        }
    }

    private void DrawPeakHold(
        DrawingContext dc,
        double width,
        double plotLeft,
        double plotHeight,
        double minDb,
        double maxDb)
    {
        double peakDb = PeakDb;
        if (!double.IsFinite(peakDb) || peakDb <= minDb + 0.5)
        {
            return;
        }

        double peakY = Math.Round(MapDbToY(peakDb, minDb, maxDb, plotHeight)) + 0.5;
        Pen peakPen = peakDb > RedThresholdDb
            ? PeakRedPen
            : (peakDb >= AmberThresholdDb ? PeakAmberPen : PeakGreenPen);
        dc.DrawLine(peakPen, new Point(plotLeft, peakY), new Point(width, peakY));
    }

    private Pen ResolveGridPen()
    {
        Brush? brush = GridBrush;
        if (brush is null)
        {
            return DefaultGridPen;
        }

        if (!ReferenceEquals(brush, _cachedGridBrush) || _cachedGridPen is null)
        {
            _cachedGridBrush = brush;
            Pen pen = new(brush, 1.0);
            if (brush.IsFrozen)
            {
                pen.Freeze();
            }

            _cachedGridPen = pen;
        }

        return _cachedGridPen;
    }

    private Pen? ResolveCustomLinePen()
    {
        Brush? brush = LineBrush;
        if (brush is null)
        {
            return null;
        }

        if (!ReferenceEquals(brush, _cachedLineBrush) || _cachedLinePen is null)
        {
            _cachedLineBrush = brush;
            Pen pen = new(brush, 1.5);
            if (brush.IsFrozen)
            {
                pen.Freeze();
            }

            _cachedLinePen = pen;
        }

        return _cachedLinePen;
    }

    private static double MapDbToY(double db, double minDb, double maxDb, double plotHeight)
    {
        double clamped = Math.Clamp(db, minDb, maxDb);
        double ratio = (clamped - minDb) / (maxDb - minDb);
        return TopPadding + ((1.0 - ratio) * plotHeight);
    }

    private static Brush GetBarBrush(double db) =>
        db > RedThresholdDb ? RedBarBrush : (db >= AmberThresholdDb ? AmberBarBrush : GreenBarBrush);

    private static Pen GetLinePen(double db) =>
        db > RedThresholdDb ? RedLinePen : (db >= AmberThresholdDb ? AmberLinePen : GreenLinePen);

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }

    private static Pen CreateFrozenPen(Color color, double thickness, DashStyle? dashStyle = null) =>
        CreateFrozenPen(CreateFrozenBrush(color), thickness, dashStyle);

    private static Pen CreateFrozenPen(Brush brush, double thickness, DashStyle? dashStyle = null)
    {
        Pen pen = new(brush, thickness);
        if (dashStyle is not null)
        {
            pen.DashStyle = dashStyle;
        }

        pen.Freeze();
        return pen;
    }
}
