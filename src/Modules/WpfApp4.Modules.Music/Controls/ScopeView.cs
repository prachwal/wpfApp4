using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Modules.Music.Controls;

/// <summary>
/// Wysokowydajny wielopasmowy wykres przebiegu (oscyloskop / histogram falowy) renderowany do <see cref="WriteableBitmap"/>.
/// Obsługuje dowolną liczbę pasów z <see cref="ScopeBuffer"/> (miks + głosy układu dźwiękowego), wyzwalanie na zboczu,
/// decymację min/max oraz automatyczne skalowanie amplitudy.
/// </summary>
public sealed class ScopeView : FrameworkElement
{
    private static readonly Brush[] DefaultPalette =
    [
        Freeze(new SolidColorBrush(Color.FromRgb(0x34, 0xD0, 0x58))),
        Freeze(new SolidColorBrush(Color.FromRgb(0x4F, 0xC3, 0xF7))),
        Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xB7, 0x4D))),
        Freeze(new SolidColorBrush(Color.FromRgb(0xF0, 0x6E, 0x9C))),
        Freeze(new SolidColorBrush(Color.FromRgb(0xB3, 0x9D, 0xDB))),
        Freeze(new SolidColorBrush(Color.FromRgb(0xE6, 0xEE, 0x6A))),
    ];

    public static readonly DependencyProperty SourceProperty = Register(nameof(Source), typeof(ScopeBuffer), null, OnSourceChanged);
    public static readonly DependencyProperty TraceBrushProperty = Register(nameof(TraceBrush), typeof(Brush), Brushes.LimeGreen);
    public static readonly DependencyProperty LaneBrushesProperty = Register(nameof(LaneBrushes), typeof(IReadOnlyList<Brush>), null);
    public static readonly DependencyProperty GridBrushProperty = Register(nameof(GridBrush), typeof(Brush), Brushes.DimGray);
    public static readonly DependencyProperty ScopeBackgroundProperty = Register(nameof(ScopeBackground), typeof(Brush), Freeze(new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x14))));
    public static readonly DependencyProperty LabelFontFamilyProperty = Register(nameof(LabelFontFamily), typeof(FontFamily), new FontFamily("Consolas"));
    public static readonly DependencyProperty WindowMillisecondsProperty = Register(nameof(WindowMilliseconds), typeof(double), 20.0);
    public static readonly DependencyProperty TriggerModeProperty = Register(nameof(TriggerMode), typeof(ScopeTriggerMode), ScopeTriggerMode.Rising);
    public static readonly DependencyProperty TriggerLevelProperty = Register(nameof(TriggerLevel), typeof(double), double.NaN);
    public static readonly DependencyProperty AutoScaleProperty = Register(nameof(AutoScale), typeof(bool), true);
    public static readonly DependencyProperty FixedAmplitudeProperty = Register(nameof(FixedAmplitude), typeof(double), 1.0);
    public static readonly DependencyProperty ShowGridProperty = Register(nameof(ShowGrid), typeof(bool), true);
    public static readonly DependencyProperty RefreshRateProperty = Register(nameof(RefreshRate), typeof(int), 30, OnRefreshRateChanged);
    public static readonly DependencyProperty EmptyTextProperty = Register(nameof(EmptyText), typeof(string), string.Empty);

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    private long[] _lastCounts = [];
    private float[] _scratch = new float[4096];
    private readonly Dictionary<(string Text, double Size, Brush Brush, double Dpi, Typeface Face), FormattedText> _texts = [];
    private readonly Dictionary<(Brush Brush, double Thickness), Pen> _pens = [];
    private WriteableBitmap? _bitmap;
    private int[] _pixels = [];

    public ScopeView()
    {
        _timer.Tick += (_, _) => RefreshIfNewData();
        Loaded += (_, _) => UpdateTimer();
        Unloaded += (_, _) => _timer.Stop();
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    public ScopeBuffer? Source
    {
        get => (ScopeBuffer?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public Brush TraceBrush
    {
        get => (Brush)GetValue(TraceBrushProperty);
        set => SetValue(TraceBrushProperty, value);
    }

    public IReadOnlyList<Brush>? LaneBrushes
    {
        get => (IReadOnlyList<Brush>?)GetValue(LaneBrushesProperty);
        set => SetValue(LaneBrushesProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public Brush ScopeBackground
    {
        get => (Brush)GetValue(ScopeBackgroundProperty);
        set => SetValue(ScopeBackgroundProperty, value);
    }

    public FontFamily LabelFontFamily
    {
        get => (FontFamily)GetValue(LabelFontFamilyProperty);
        set => SetValue(LabelFontFamilyProperty, value);
    }

    public double WindowMilliseconds
    {
        get => (double)GetValue(WindowMillisecondsProperty);
        set => SetValue(WindowMillisecondsProperty, value);
    }

    public ScopeTriggerMode TriggerMode
    {
        get => (ScopeTriggerMode)GetValue(TriggerModeProperty);
        set => SetValue(TriggerModeProperty, value);
    }

    public double TriggerLevel
    {
        get => (double)GetValue(TriggerLevelProperty);
        set => SetValue(TriggerLevelProperty, value);
    }

    public bool AutoScale
    {
        get => (bool)GetValue(AutoScaleProperty);
        set => SetValue(AutoScaleProperty, value);
    }

    public double FixedAmplitude
    {
        get => (double)GetValue(FixedAmplitudeProperty);
        set => SetValue(FixedAmplitudeProperty, value);
    }

    public bool ShowGrid
    {
        get => (bool)GetValue(ShowGridProperty);
        set => SetValue(ShowGridProperty, value);
    }

    public int RefreshRate
    {
        get => (int)GetValue(RefreshRateProperty);
        set => SetValue(RefreshRateProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        double width = RenderSize.Width;
        double height = RenderSize.Height;
        drawingContext.DrawRectangle(ScopeBackground, null, new Rect(RenderSize));
        if (width <= 0 || height <= 0) return;

        Pen gridPen = PenFor(GridBrush, 0.5);
        if (ShowGrid)
        {
            for (int i = 0; i <= 10; i++)
            {
                double x = width * i / 10.0;
                drawingContext.DrawLine(gridPen, new Point(x, 0), new Point(x, height));
            }
        }

        List<Lane> lanes = CollectLanes();
        Typeface typeface = new(LabelFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        if (lanes.Count == 0)
        {
            if (!string.IsNullOrEmpty(EmptyText))
            {
                FormattedText empty = TextFor(EmptyText, 12, GridBrush, typeface, pixelsPerDip);
                drawingContext.DrawText(empty, new Point((width - empty.Width) / 2, (height - empty.Height) / 2));
            }

            return;
        }

        double scale = pixelsPerDip;
        int pixelWidth = Math.Max(1, (int)Math.Ceiling(width * scale));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(height * scale));
        if (_bitmap is null || _bitmap.PixelWidth != pixelWidth || _bitmap.PixelHeight != pixelHeight)
        {
            _bitmap = new WriteableBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32, null);
            _pixels = new int[pixelWidth * pixelHeight];
        }
        else
        {
            Array.Clear(_pixels);
        }

        double laneHeight = height / lanes.Count;
        for (int lane = 1; lane < lanes.Count; lane++)
        {
            drawingContext.DrawLine(gridPen, new Point(0, lane * laneHeight), new Point(width, lane * laneHeight));
        }

        for (int index = 0; index < lanes.Count; index++)
        {
            Lane lane = lanes[index];
            Brush brush = PickBrush(index);
            double top = index * laneHeight;
            double midY = top + (laneHeight / 2.0);
            double amplitude = ScaleFor(lane.Samples);
            double half = laneHeight * 0.42;
            if (ShowGrid)
            {
                drawingContext.DrawLine(gridPen, new Point(0, midY), new Point(width, midY));
            }

            Plot(lane, brush is SolidColorBrush solid ? solid.Color : Colors.White, width, midY, half, amplitude, scale, pixelWidth, pixelHeight);
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, pixelWidth, pixelHeight), _pixels, pixelWidth * 4, 0);
        drawingContext.DrawImage(_bitmap, new Rect(0, 0, width, height));

        for (int index = 0; index < lanes.Count; index++)
        {
            drawingContext.DrawText(TextFor(lanes[index].Name, 11, PickBrush(index), typeface, pixelsPerDip), new Point(6, (index * laneHeight) + 2));
        }

        string timeText = string.Create(CultureInfo.InvariantCulture, $"{WindowMilliseconds:0.#} ms");
        FormattedText timeBase = TextFor(timeText, 10, GridBrush, typeface, pixelsPerDip);
        drawingContext.DrawText(timeBase, new Point(width - timeBase.Width - 6, height - timeBase.Height - 2));
    }

    private FormattedText TextFor(string text, double size, Brush brush, Typeface face, double dpi)
    {
        (string, double, Brush, double, Typeface) key = (text, size, brush, dpi, face);
        if (_texts.TryGetValue(key, out FormattedText? cached)) return cached;
        if (_texts.Count > 64) _texts.Clear();
        return _texts[key] = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, dpi);
    }

    private Pen PenFor(Brush brush, double thickness)
    {
        if (_pens.TryGetValue((brush, thickness), out Pen? cached)) return cached;
        if (_pens.Count > 32) _pens.Clear();
        return _pens[(brush, thickness)] = CreatePen(brush, thickness);
    }

    private List<Lane> CollectLanes()
    {
        List<Lane> lanes = [];
        if (Source is not { } source) return lanes;

        int window = Math.Max(16, (int)(WindowMilliseconds * source.SampleRate / 1000.0));
        int search = Math.Min(source.Capacity, window * 3);
        if (_scratch.Length < search) _scratch = new float[search];

        for (int lane = 0; lane < source.LaneCount; lane++)
        {
            int count = source.CopyLast(lane, _scratch.AsSpan(0, search));
            ReadOnlySpan<float> data = _scratch.AsSpan(0, count);
            int start = ScopeTrigger.FindStart(data, window, TriggerMode, (float)TriggerLevel);
            int length = Math.Min(window, data.Length - start);
            lanes.Add(new Lane(source.LaneNames[lane], length > 0 ? data.Slice(start, length).ToArray() : []));
        }

        return lanes;
    }

    private void Plot(Lane lane, Color color, double width, double midY, double half, double amplitude, double scale, int pixelWidth, int pixelHeight)
    {
        float[] samples = lane.Samples;
        if (samples.Length == 0) return;

        int argb = unchecked((int)(0xFF000000u | (uint)(color.R << 16) | (uint)(color.G << 8) | color.B));
        int Y(float v) => (int)Math.Round((midY - (Math.Clamp(v / amplitude, -1.0, 1.0) * half)) * scale);

        if (samples.Length > width * 2)
        {
            int columns = Math.Max(1, (int)width);
            (float Min, float Max)[] minMax = new (float Min, float Max)[columns];
            ScopeDecimator.MinMax(samples, columns, minMax);
            for (int column = 0; column < columns; column++)
            {
                int x = (int)((column + 0.5) * scale);
                Line(x, Y(minMax[column].Min), x, Y(minMax[column].Max), argb, pixelWidth, pixelHeight);
            }

            return;
        }

        int previousX = 0;
        int previousY = Y(samples[0]);
        for (int i = 1; i < samples.Length; i++)
        {
            int x = (int)Math.Round(width * i / Math.Max(1, samples.Length - 1) * scale);
            int y = Y(samples[i]);
            Line(previousX, previousY, x, y, argb, pixelWidth, pixelHeight);
            previousX = x;
            previousY = y;
        }
    }

    private void Line(int x0, int y0, int x1, int y1, int argb, int pixelWidth, int pixelHeight)
    {
        int dx = Math.Abs(x1 - x0);
        int dy = -Math.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1;
        int sy = y0 < y1 ? 1 : -1;
        int error = dx + dy;
        while (true)
        {
            if ((uint)x0 < (uint)pixelWidth && (uint)y0 < (uint)pixelHeight)
            {
                _pixels[(y0 * pixelWidth) + x0] = argb;
            }

            if (x0 == x1 && y0 == y1) return;
            int doubled = 2 * error;
            if (doubled >= dy) { error += dy; x0 += sx; }
            if (doubled <= dx) { error += dx; y0 += sy; }
        }
    }

    private double ScaleFor(ReadOnlySpan<float> samples)
    {
        if (!AutoScale) return Math.Max(FixedAmplitude, 1e-6);
        float peak = 0f;
        foreach (float sample in samples) peak = Math.Max(peak, Math.Abs(sample));
        return Math.Max(peak * 1.1, 0.02);
    }

    private Brush PickBrush(int index)
    {
        if (LaneBrushes is { Count: > 0 } brushes) return brushes[index % brushes.Count];
        bool multiple = Source is { LaneCount: > 1 };
        return multiple ? DefaultPalette[index % DefaultPalette.Length] : TraceBrush;
    }

    private void RefreshIfNewData()
    {
        if (Source is not { } source) return;
        if (_lastCounts.Length != source.LaneCount) _lastCounts = new long[source.LaneCount];

        bool changed = false;
        for (int lane = 0; lane < source.LaneCount; lane++)
        {
            long total = source.TotalWritten(lane);
            if (total != _lastCounts[lane])
            {
                _lastCounts[lane] = total;
                changed = true;
            }
        }

        if (changed) InvalidateVisual();
    }

    private void UpdateTimer()
    {
        _timer.Interval = TimeSpan.FromMilliseconds(1000.0 / Math.Clamp(RefreshRate, 1, 120));
        if (IsLoaded && Source is not null) _timer.Start();
        else _timer.Stop();
    }

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ScopeView view = (ScopeView)d;
        view._lastCounts = [];
        view.UpdateTimer();
        view.InvalidateVisual();
    }

    private static void OnRefreshRateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ScopeView)d).UpdateTimer();

    private static DependencyProperty Register(string name, Type type, object? defaultValue, PropertyChangedCallback? changed = null) =>
        DependencyProperty.Register(name, type, typeof(ScopeView), new FrameworkPropertyMetadata(defaultValue, FrameworkPropertyMetadataOptions.AffectsRender, changed));

    private static Pen CreatePen(Brush brush, double thickness)
    {
        Pen pen = new(brush, thickness);
        if (pen.CanFreeze) pen.Freeze();
        return pen;
    }

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private readonly record struct Lane(string Name, float[] Samples);
}
