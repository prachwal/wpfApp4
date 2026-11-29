using System.Windows;
using System.Windows.Input;
using WpfApp4.Services;

namespace WpfApp4.Behaviors;

public interface IConsoleKeyboardSink
{
    void TypeText(string text);
}

/// <summary>A sink that also wants keys with no terminal meaning, including how long they stay down.</summary>
public interface IConsoleKeyHandler
{
    /// <summary>True when the machine took the key; otherwise it keeps its usual meaning.</summary>
    bool HandleKeyDown(Key key, ModifierKeys modifiers);

    void HandleKeyUp(Key key);

    /// <summary>The screen lost the focus, so no key up will arrive.</summary>
    void ReleaseKeys();
}

/// <summary>Forwards keys typed on the focused screen to the machine's keyboard, like a serial terminal.</summary>
public static class ConsoleKeyboardBehavior
{
    public static readonly DependencyProperty SinkProperty = DependencyProperty.RegisterAttached(
        "Sink", typeof(IConsoleKeyboardSink), typeof(ConsoleKeyboardBehavior), new PropertyMetadata(null, OnSinkChanged));

    public static IConsoleKeyboardSink? GetSink(DependencyObject obj) => (IConsoleKeyboardSink?)obj?.GetValue(SinkProperty);

    public static void SetSink(DependencyObject obj, IConsoleKeyboardSink? value) => obj?.SetValue(SinkProperty, value);

    /// <summary>Control keys that do not arrive as text input.</summary>
    public static string? MapKey(Key key) => key switch
    {
        Key.Enter => "\r",
        Key.Back => "\b",
        Key.Space => " ",
        Key.Escape => "\u001B",
        // Arrow keys travel as arrow characters; machines without arrow keys ignore them.
        Key.Left => "\u2190",
        Key.Up => "\u2191",
        Key.Right => "\u2192",
        Key.Down => "\u2193",
        _ => null,
    };

    private static void OnSinkChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
        {
            return;
        }

        element.PreviewMouseDown -= OnMouseDown;
        element.PreviewTextInput -= OnTextInput;
        element.PreviewKeyDown -= OnKeyDown;
        element.PreviewKeyUp -= OnKeyUp;
        element.LostKeyboardFocus -= OnLostFocus;
        if (e.NewValue is not null)
        {
            element.Focusable = true;
            element.PreviewMouseDown += OnMouseDown;
            element.PreviewTextInput += OnTextInput;
            element.PreviewKeyDown += OnKeyDown;
            element.PreviewKeyUp += OnKeyUp;
            element.LostKeyboardFocus += OnLostFocus;
        }
    }

    private static void OnMouseDown(object sender, MouseButtonEventArgs e) => _ = Keyboard.Focus((UIElement)sender);

    private static void OnTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.Text) && GetSink((DependencyObject)sender) is { } sink)
        {
            sink.TypeText(e.Text);
            e.Handled = true;
        }
    }

    private static void OnKeyDown(object sender, KeyEventArgs e)
    {
        // InputModifiers also carries the modifiers of keys injected through MCP.
        ModifierKeys modifiers = InputModifiers.Current;
        if (GetSink((DependencyObject)sender) is IConsoleKeyHandler handler
            && handler.HandleKeyDown(RealKey(e), modifiers))
        {
            e.Handled = true;
            return;
        }

        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0
            && MapKey(e.Key) is { } text && GetSink((DependencyObject)sender) is { } sink)
        {
            sink.TypeText(text);
            e.Handled = true;
        }
    }

    private static void OnKeyUp(object sender, KeyEventArgs e) =>
        (GetSink((DependencyObject)sender) as IConsoleKeyHandler)?.HandleKeyUp(RealKey(e));

    private static void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        (GetSink((DependencyObject)sender) as IConsoleKeyHandler)?.ReleaseKeys();

    private static Key RealKey(KeyEventArgs e) => e.Key == Key.System ? e.SystemKey : e.Key;
}
