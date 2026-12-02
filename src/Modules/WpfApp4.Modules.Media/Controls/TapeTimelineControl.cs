using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Modules.Media.Controls;

/// <summary>
/// Tape timeline: each segment's width is proportional to its duration and its colour follows its kind (leader, data,
/// silence). A click reports the segment through <see cref="SegmentCommand"/>.
/// </summary>
public sealed class TapeTimelineControl : FrameworkElement
{
    private static readonly Brush LeaderBrush = Frozen(0xFFF59E0B);
    private static readonly Brush DataBrush = Frozen(0xFF3B82F6);
    private static readonly Brush SilenceBrush = Frozen(0xFFD1D5DB);
    private static readonly Brush OtherBrush = Frozen(0xFF9CA3AF);
    private static readonly Pen SelectionPen = FrozenPen(0xFF111827, 2);

    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments),
        typeof(IReadOnlyList<TapeSegment>),
        typeof(TapeTimelineControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex),
        typeof(int),
        typeof(TapeTimelineControl),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SegmentCommandProperty = DependencyProperty.Register(
        nameof(SegmentCommand),
        typeof(ICommand),
        typeof(TapeTimelineControl));

    public IReadOnlyList<TapeSegment>? Segments
    {
        get => (IReadOnlyList<TapeSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public ICommand? SegmentCommand
    {
        get => (ICommand?)GetValue(SegmentCommandProperty);
        set => SetValue(SegmentCommandProperty, value);
    }

    private static SolidColorBrush Frozen(uint argb)
    {
        SolidColorBrush brush = new(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(uint argb, double width)
    {
        Pen pen = new(Frozen(argb), width);
        pen.Freeze();
        return pen;
    }

    private double TotalSeconds => Segments is { Count: > 0 } segments ? (segments[^1].Start + segments[^1].Length).TotalSeconds : 0;

    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Segments is not { Count: > 0 } segments || TotalSeconds <= 0 || ActualWidth <= 0)
        {
            return;
        }

        double scale = ActualWidth / TotalSeconds;
        for (int index = 0; index < segments.Count; index++)
        {
            TapeSegment segment = segments[index];
            Brush brush = segment.Kind switch
            {
                "leader" => LeaderBrush,
                "dane" => DataBrush,
                "cisza" => SilenceBrush,
                _ => OtherBrush,
            };
            Rect rect = new(segment.Start.TotalSeconds * scale, 0, Math.Max(segment.Length.TotalSeconds * scale, 1), ActualHeight);
            drawingContext.DrawRectangle(brush, index == SelectedIndex ? SelectionPen : null, rect);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Segments is not { Count: > 0 } segments || TotalSeconds <= 0 || ActualWidth <= 0)
        {
            return;
        }

        double seconds = e.GetPosition(this).X / ActualWidth * TotalSeconds;
        for (int index = 0; index < segments.Count; index++)
        {
            TapeSegment segment = segments[index];
            if (seconds < segment.Start.TotalSeconds || seconds > (segment.Start + segment.Length).TotalSeconds)
            {
                continue;
            }

            if (SegmentCommand?.CanExecute(index) == true)
            {
                SegmentCommand.Execute(index);
            }

            return;
        }
    }
}
