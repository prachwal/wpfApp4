using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfApp4.Modules.Music.Controls;

/// <summary>
/// Klawiatura pianina testera AdLib: klawisze rysowane w <see cref="OnRender"/>. Obsługuje mysz i klawiaturę komputera
/// (gdy element ma fokus); dźwięk idzie przez polecenia <see cref="NoteOnCommand"/> / <see cref="NoteOffCommand"/>.
/// </summary>
public sealed class PianoKeyboard : FrameworkElement
{
    private const int Keys = 25;   // dwie oktawy + C
    private const double WhiteHeight = 130;
    private const double BlackWidth = 22;
    private const double BlackHeight = 80;

    private static readonly Brush WhiteBrush = CreateBrush(Colors.White);
    private static readonly Brush BlackBrush = CreateBrush(Colors.Black);
    private static readonly Brush PressedBrush = CreateBrush(Colors.Orange);
    private static readonly Brush StrokeBrush = CreateBrush(Colors.Gray);
    private static readonly Pen StrokePen = CreatePen();

    private static readonly Dictionary<Key, int> KeyMap = new()
    {
        [Key.Z] = 0, [Key.S] = 1, [Key.X] = 2, [Key.D] = 3, [Key.C] = 4, [Key.V] = 5, [Key.G] = 6, [Key.B] = 7, [Key.H] = 8, [Key.N] = 9, [Key.J] = 10, [Key.M] = 11,
        [Key.Q] = 12, [Key.D2] = 13, [Key.W] = 14, [Key.D3] = 15, [Key.E] = 16, [Key.R] = 17, [Key.D5] = 18, [Key.T] = 19, [Key.D6] = 20, [Key.Y] = 21, [Key.D7] = 22, [Key.U] = 23, [Key.I] = 24,
    };

    private readonly HashSet<int> _pressed = [];
    private readonly HashSet<Key> _held = [];
    private int? _mouseKey;

    public static readonly DependencyProperty NoteOnCommandProperty = DependencyProperty.Register(
        nameof(NoteOnCommand), typeof(ICommand), typeof(PianoKeyboard));

    public static readonly DependencyProperty NoteOffCommandProperty = DependencyProperty.Register(
        nameof(NoteOffCommand), typeof(ICommand), typeof(PianoKeyboard));

    /// <summary>Polecenie wywoływane po naciśnięciu klawisza; parametr to numer półtonu od pierwszego „C”.</summary>
    public ICommand? NoteOnCommand { get => (ICommand?)GetValue(NoteOnCommandProperty); set => SetValue(NoteOnCommandProperty, value); }

    /// <summary>Polecenie wywoływane po zwolnieniu klawisza; parametr to numer półtonu od pierwszego „C”.</summary>
    public ICommand? NoteOffCommand { get => (ICommand?)GetValue(NoteOffCommandProperty); set => SetValue(NoteOffCommandProperty, value); }

    public PianoKeyboard()
    {
        Focusable = true;
        MinHeight = WhiteHeight;
        MinWidth = 540;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!e.IsRepeat && PressFromKeyboard(e.Key)) e.Handled = true;
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (ReleaseFromKeyboard(e.Key)) e.Handled = true;
        base.OnKeyUp(e);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ReleaseAll();
        base.OnLostKeyboardFocus(e);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var white = ActualWidth / 15;
        var column = 0;
        for (var key = 0; key < Keys; key++)
        {
            if (IsBlack(key)) continue;
            DrawKey(drawingContext, column++ * white, white - 1, ActualHeight, _pressed.Contains(key));
        }

        column = 0;
        for (var key = 0; key < Keys; key++)
        {
            if (!IsBlack(key))
            {
                column++;
                continue;
            }

            DrawKey(drawingContext, column * white - (BlackWidth / 2), BlackWidth, BlackHeight, _pressed.Contains(key));
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Focus();
        if (KeyAt(e.GetPosition(this)) is not { } key) return;
        _mouseKey = key;
        CaptureMouse();
        Press(key);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_mouseKey is { } key) Release(key);
        _mouseKey = null;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_mouseKey is { } key) Release(key);
        _mouseKey = null;
        base.OnLostMouseCapture(e);
    }

    private bool PressFromKeyboard(Key key)
    {
        if (!KeyMap.TryGetValue(key, out var semitone) || !_held.Add(key)) return false;
        Press(semitone);
        return true;
    }

    private bool ReleaseFromKeyboard(Key key)
    {
        if (!_held.Remove(key)) return false;
        Release(KeyMap[key]);
        return true;
    }

    private void ReleaseAll()
    {
        foreach (var key in _held.ToArray()) ReleaseFromKeyboard(key);
    }

    private static bool IsBlack(int key) => (key % 12) is 1 or 3 or 6 or 8 or 10;

    private static SolidColorBrush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen CreatePen()
    {
        var pen = new Pen(StrokeBrush, 1);
        pen.Freeze();
        return pen;
    }

    private static void DrawKey(DrawingContext dc, double x, double width, double height, bool pressed)
    {
        var fill = pressed ? PressedBrush : BlackBrush;
        if (height >= WhiteHeight) fill = pressed ? PressedBrush : WhiteBrush;
        dc.DrawRoundedRectangle(fill, StrokePen, new Rect(x, 0, width, height), 2, 2);
    }

    private int? KeyAt(Point position)
    {
        var white = ActualWidth / 15;
        var column = 0;
        for (var key = 0; key < Keys; key++)
        {
            if (IsBlack(key)) continue;
            var left = column++ * white;
            if (position.X >= left && position.X <= left + white) return key;
        }

        column = 0;
        for (var key = 0; key < Keys; key++)
        {
            if (!IsBlack(key))
            {
                column++;
                continue;
            }

            var left = column * white - (BlackWidth / 2);
            if (position.X >= left && position.X <= left + BlackWidth && position.Y <= BlackHeight) return key;
        }

        return null;
    }

    private void Press(int key)
    {
        if (!_pressed.Add(key)) return;
        InvalidateVisual();
        NoteOnCommand?.Execute(key);
    }

    private void Release(int key)
    {
        if (!_pressed.Remove(key)) return;
        InvalidateVisual();
        NoteOffCommand?.Execute(key);
    }
}
