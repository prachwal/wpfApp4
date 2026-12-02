using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using WpfApp4.Services;

namespace WpfApp4.Modules.ZxSpectrum.Behaviors;

public interface IZxKeyboardSink
{
    void SendTextInput(string text);

    void SetMatrixKey(int row, int col, bool pressed);
}

/// <summary>
/// Attached WPF behavior that focuses the ZX Spectrum CRT display on load/click and forwards
/// physical keyboard text and control keys to the emulated 8x5 keyboard matrix without code-behind logic.
/// </summary>
public static class ZxKeyboardBehavior
{
    private const int CapsShiftRow = 0;
    private const int CapsShiftCol = 0;
    private const int SymbolShiftRow = 7;
    private const int SymbolShiftCol = 1;

    public static readonly DependencyProperty SinkProperty = DependencyProperty.RegisterAttached(
        "Sink",
        typeof(IZxKeyboardSink),
        typeof(ZxKeyboardBehavior),
        new PropertyMetadata(null, OnSinkChanged));

    public static IZxKeyboardSink? GetSink(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (IZxKeyboardSink?)obj.GetValue(SinkProperty);
    }

    public static void SetSink(DependencyObject obj, IZxKeyboardSink? value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.SetValue(SinkProperty, value);
    }

    private static void OnSinkChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        if (e.OldValue is not null)
        {
            element.Loaded -= OnElementLoaded;
            element.PreviewMouseDown -= OnPreviewMouseDown;
            element.PreviewKeyDown -= OnPreviewKeyDown;
            element.PreviewKeyUp -= OnPreviewKeyUp;
            element.PreviewTextInput -= OnPreviewTextInput;
            element.LostKeyboardFocus -= OnLostKeyboardFocus;
        }

        if (e.NewValue is not null)
        {
            element.Focusable = true;
            element.Loaded += OnElementLoaded;
            element.PreviewMouseDown += OnPreviewMouseDown;
            element.PreviewKeyDown += OnPreviewKeyDown;
            element.PreviewKeyUp += OnPreviewKeyUp;
            element.PreviewTextInput += OnPreviewTextInput;
            element.LostKeyboardFocus += OnLostKeyboardFocus;
        }
    }

    private static void OnElementLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            _ = element.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(element));
        }
    }

    private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            _ = Keyboard.Focus(element);
        }
    }

    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is not DependencyObject d || GetSink(d) is not { } sink || string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        if ((InputModifiers.Current & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
        {
            return;
        }

        bool sentAny = false;
        foreach (char ch in e.Text)
        {
            if (ch is (>= ' ' and <= '~') or '£')
            {
                sink.SendTextInput(ch.ToString());
                sentAny = true;
            }
        }

        if (sentAny)
        {
            e.Handled = true;
        }
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not DependencyObject d || GetSink(d) is not { } sink)
        {
            return;
        }

        ModifierKeys mods = InputModifiers.Current;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (IsExtendedModeShiftChord(key, mods))
        {
            sink.SetMatrixKey(CapsShiftRow, CapsShiftCol, true);
            sink.SetMatrixKey(SymbolShiftRow, SymbolShiftCol, true);
            e.Handled = true;
            return;
        }

        if ((mods & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
        {
            return;
        }

        if (TryMapMatrixCombo(key, out int row, out int col, out bool capsShift))
        {
            if (capsShift)
            {
                sink.SetMatrixKey(CapsShiftRow, CapsShiftCol, true);
            }

            sink.SetMatrixKey(row, col, true);
            e.Handled = true;
            return;
        }

        string? mapped = key switch
        {
            Key.Enter => "\r",
            Key.Space => " ",
            Key.Back => "\b",
            Key.Delete => "\b",
            _ => null
        };

        if (mapped is not null)
        {
            sink.SendTextInput(mapped);
            e.Handled = true;
        }
    }

    private static void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (sender is not DependencyObject d || GetSink(d) is not { } sink)
        {
            return;
        }

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (IsExtendedModeShiftChord(key, InputModifiers.Current))
        {
            sink.SetMatrixKey(CapsShiftRow, CapsShiftCol, false);
            sink.SetMatrixKey(SymbolShiftRow, SymbolShiftCol, false);
            e.Handled = true;
            return;
        }

        if (TryMapMatrixCombo(key, out int row, out int col, out bool capsShift))
        {
            sink.SetMatrixKey(row, col, false);
            if (capsShift)
            {
                sink.SetMatrixKey(CapsShiftRow, CapsShiftCol, false);
            }

            e.Handled = true;
        }
    }

    private static void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not DependencyObject d || GetSink(d) is not { } sink)
        {
            return;
        }

        // Release any held CAPS SHIFT / cursor / BREAK matrix keys when focus leaves the CRT
        sink.SetMatrixKey(CapsShiftRow, CapsShiftCol, false);
        sink.SetMatrixKey(3, 4, false);
        sink.SetMatrixKey(4, 2, false);
        sink.SetMatrixKey(4, 3, false);
        sink.SetMatrixKey(4, 4, false);
        sink.SetMatrixKey(7, 0, false);
        sink.SetMatrixKey(SymbolShiftRow, SymbolShiftCol, false);
    }

    internal static bool IsExtendedModeShiftChord(Key key, ModifierKeys modifiers) =>
        (modifiers & ModifierKeys.Alt) == 0
        && (((key is Key.LeftShift or Key.RightShift) && (modifiers & ModifierKeys.Control) != 0)
            || ((key is Key.LeftCtrl or Key.RightCtrl) && (modifiers & ModifierKeys.Shift) != 0));

    private static bool TryMapMatrixCombo(Key key, out int row, out int col, out bool capsShift)
    {
        switch (key)
        {
            case Key.Left:
                row = 3; col = 4; capsShift = true; return true;
            case Key.Down:
                row = 4; col = 4; capsShift = true; return true;
            case Key.Up:
                row = 4; col = 3; capsShift = true; return true;
            case Key.Right:
                row = 4; col = 2; capsShift = true; return true;
            case Key.Escape:
                row = 7; col = 0; capsShift = true; return true;
            default:
                row = 0; col = 0; capsShift = false; return false;
        }
    }
}
