using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Modules.Media.Controls;

/// <summary>
/// Sector map of a disk: one row per track, one block per side, one cell per sector, coloured by its state. The sectors of
/// the selected entry are marked; a click reports the sector through <see cref="SectorCommand"/>.
/// </summary>
public sealed class SectorMapControl : FrameworkElement
{
    private const double SideGap = 8;
    private static readonly Brush FreeBrush = Frozen(0xFFE5E7EB);
    private static readonly Brush UsedBrush = Frozen(0xFF3B82F6);
    private static readonly Brush SystemBrush = Frozen(0xFFF59E0B);
    private static readonly Brush BadBrush = Frozen(0xFFEF4444);
    private static readonly Brush UnknownBrush = Frozen(0xFF9CA3AF);
    private static readonly Brush MarkBrush = Frozen(0xFF16A34A);
    private static readonly Pen SelectionPen = FrozenPen(0xFF111827, 1.2);

    private HashSet<(int Side, int Track, int Sector)> _marked = [];

    public static readonly DependencyProperty ImageProperty = DependencyProperty.Register(
        nameof(Image),
        typeof(IMediaImage),
        typeof(SectorMapControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HighlightProperty = DependencyProperty.Register(
        nameof(Highlight),
        typeof(IReadOnlyList<(int Side, int Track, int Sector)>),
        typeof(SectorMapControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnHighlightChanged));

    public static readonly DependencyProperty SelectedSectorProperty = DependencyProperty.Register(
        nameof(SelectedSector),
        typeof((int Side, int Track, int Sector)?),
        typeof(SectorMapControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SectorCommandProperty = DependencyProperty.Register(
        nameof(SectorCommand),
        typeof(ICommand),
        typeof(SectorMapControl));

    public IMediaImage? Image
    {
        get => (IMediaImage?)GetValue(ImageProperty);
        set => SetValue(ImageProperty, value);
    }

    public IReadOnlyList<(int Side, int Track, int Sector)>? Highlight
    {
        get => (IReadOnlyList<(int Side, int Track, int Sector)>?)GetValue(HighlightProperty);
        set => SetValue(HighlightProperty, value);
    }

    public (int Side, int Track, int Sector)? SelectedSector
    {
        get => ((int Side, int Track, int Sector)?)GetValue(SelectedSectorProperty);
        set => SetValue(SelectedSectorProperty, value);
    }

    public ICommand? SectorCommand
    {
        get => (ICommand?)GetValue(SectorCommandProperty);
        set => SetValue(SectorCommandProperty, value);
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

    private static Brush BrushFor(SectorState state) => state switch
    {
        SectorState.Free => FreeBrush,
        SectorState.Used => UsedBrush,
        SectorState.System => SystemBrush,
        SectorState.Bad => BadBrush,
        _ => UnknownBrush,
    };

    private static void OnHighlightChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SectorMapControl map)
        {
            map._marked = e.NewValue is IReadOnlyList<(int Side, int Track, int Sector)> list ? [.. list] : [];
        }
    }

    private bool TryLayout(out DiskGeometryInfo geometry, out double blockWidth, out double cellWidth, out double cellHeight)
    {
        geometry = Image?.Geometry!;
        blockWidth = cellWidth = cellHeight = 0;
        if (geometry is null || geometry.Tracks <= 0 || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return false;
        }

        int maxSectors = 0;
        for (int side = 0; side < geometry.Sides; side++)
        {
            for (int track = geometry.FirstTrack; track < geometry.FirstTrack + geometry.Tracks; track++)
            {
                maxSectors = Math.Max(maxSectors, geometry.SectorsOnTrack(side, track));
            }
        }

        if (maxSectors == 0)
        {
            return false;
        }

        // perf-todo: one rectangle per sector. A large hard disk (100k+ sectors) needs per-track runs or a cached bitmap; fine for floppies and small volumes.
        blockWidth = (ActualWidth - (SideGap * (geometry.Sides - 1))) / geometry.Sides;
        cellWidth = blockWidth / maxSectors;
        cellHeight = ActualHeight / geometry.Tracks;
        return true;
    }

    // perf-reviewed 2026-12-02: no object is created per sector. Rect and the tuples are structs, brushes and pens are frozen
    // statics, the marked set is rebuilt only when Highlight changes, and GetSector returns a struct. This is UI drawing, not the
    // emulation hot path, so no before/after timing was taken.
    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Image is not { } image || !TryLayout(out DiskGeometryInfo geometry, out double blockWidth, out double cellWidth, out double cellHeight))
        {
            return;
        }

        (int Side, int Track, int Sector)? selected = SelectedSector;
        for (int side = 0; side < geometry.Sides; side++)
        {
            double left = side * (blockWidth + SideGap);
            for (int row = 0; row < geometry.Tracks; row++)
            {
                int track = geometry.FirstTrack + row;
                int sectors = geometry.SectorsOnTrack(side, track);
                for (int sector = 0; sector < sectors; sector++)
                {
                    Rect rect = new(left + (sector * cellWidth), row * cellHeight, Math.Max(cellWidth - 0.6, 0.5), Math.Max(cellHeight - 0.6, 0.5));
                    Brush brush = _marked.Contains((side, track, sector)) ? MarkBrush : BrushFor(image.GetSector(side, track, sector).State);
                    Pen? pen = selected == (side, track, sector) ? SelectionPen : null;
                    drawingContext.DrawRectangle(brush, pen, rect);
                }
            }
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!TryLayout(out DiskGeometryInfo geometry, out double blockWidth, out double cellWidth, out double cellHeight))
        {
            return;
        }

        Point point = e.GetPosition(this);
        int side = Math.Clamp((int)(point.X / (blockWidth + SideGap)), 0, geometry.Sides - 1);
        int row = (int)(point.Y / cellHeight);
        if (row < 0 || row >= geometry.Tracks)
        {
            return;
        }

        int track = geometry.FirstTrack + row;
        int sector = (int)((point.X - (side * (blockWidth + SideGap))) / cellWidth);
        if (sector < 0 || sector >= geometry.SectorsOnTrack(side, track))
        {
            return;
        }

        (int Side, int Track, int Sector) location = (side, track, sector);
        if (SectorCommand?.CanExecute(location) == true)
        {
            SectorCommand.Execute(location);
        }
    }
}
