using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using WpfApp4.Services;

namespace WpfApp4.Modules.Amstrad.Behaviors;

public interface ICpcKeyboardSink
{
    void SendTextInput(string text);
}

/// <summary>
/// Attached WPF behavior that focuses the Amstrad CPC CRT display on load/click and forwards
/// physical keyboard text and control keys to the emulated CPC keyboard matrix without code-behind logic.
/// </summary>
public static class CpcKeyboardBehavior
{
    public static readonly DependencyProperty SinkProperty = DependencyProperty.RegisterAttached(
        "Sink",
        typeof(ICpcKeyboardSink),
        typeof(CpcKeyboardBehavior),
        new PropertyMetadata(null, OnSinkChanged));

    public static ICpcKeyboardSink? GetSink(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (ICpcKeyboardSink?)obj.GetValue(SinkProperty);
    }

    public static void SetSink(DependencyObject obj, ICpcKeyboardSink? value)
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
            element.PreviewTextInput -= OnPreviewTextInput;
        }

        if (e.NewValue is not null)
        {
            element.Focusable = true;
            element.Loaded += OnElementLoaded;
            element.PreviewMouseDown += OnPreviewMouseDown;
            element.PreviewKeyDown += OnPreviewKeyDown;
            element.PreviewTextInput += OnPreviewTextInput;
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
            if (ch is >= ' ' and <= '~')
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
        if ((mods & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
        {
            return;
        }

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        string? mapped = key switch
        {
            Key.Enter => "\r",
            Key.Space => " ",
            Key.Back => "\b",
            Key.Delete => "\x7F",
            Key.Tab => "\t",
            Key.Escape => "\x1B",
            Key.Up => "\x1B[A",
            Key.Down => "\x1B[B",
            Key.Right => "\x1B[C",
            Key.Left => "\x1B[D",
            _ => null
        };

        if (mapped is not null)
        {
            sink.SendTextInput(mapped);
            e.Handled = true;
        }
    }
}
