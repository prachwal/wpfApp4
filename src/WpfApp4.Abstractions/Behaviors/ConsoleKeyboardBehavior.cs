using System.Windows;
using System.Windows.Input;

namespace WpfApp4.Behaviors;

public interface IConsoleKeyboardSink
{
    void TypeText(string text);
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
        if (e.NewValue is not null)
        {
            element.Focusable = true;
            element.PreviewMouseDown += OnMouseDown;
            element.PreviewTextInput += OnTextInput;
            element.PreviewKeyDown += OnKeyDown;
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
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0
            && MapKey(e.Key) is { } text && GetSink((DependencyObject)sender) is { } sink)
        {
            sink.TypeText(text);
            e.Handled = true;
        }
    }
}
