using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using WpfApp4.Services;

namespace WpfApp4.Modules.Kaypro.Behaviors;

public interface IKayproKeyboardSink
{
    void SendTextInput(string text);
}

/// <summary>
/// Attached WPF behavior that focuses the Kaypro CRT display on load/click and forwards
/// physical keyboard text, Ctrl+A..Z control codes, and ADM-3A navigation keys without code-behind logic.
/// </summary>
public static class KayproKeyboardBehavior
{
    public static readonly DependencyProperty SinkProperty = DependencyProperty.RegisterAttached(
        "Sink",
        typeof(IKayproKeyboardSink),
        typeof(KayproKeyboardBehavior),
        new PropertyMetadata(null, OnSinkChanged));

    public static IKayproKeyboardSink? GetSink(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (IKayproKeyboardSink?)obj.GetValue(SinkProperty);
    }

    public static void SetSink(DependencyObject obj, IKayproKeyboardSink? value)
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
        if ((mods & ModifierKeys.Alt) != 0)
        {
            return;
        }

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if ((mods & ModifierKeys.Control) != 0)
        {
            if (key is >= Key.A and <= Key.Z)
            {
                char ctrlChar = (char)(1 + (key - Key.A));
                sink.SendTextInput(ctrlChar.ToString());
                e.Handled = true;
            }

            return;
        }

        string? mapped = key switch
        {
            Key.Enter => "\r",
            Key.Space => " ",
            Key.Back => "\b",
            Key.Delete => "\x7F",
            Key.Tab => "\t",
            Key.Escape => "\x1B",
            Key.Left => "\x08",
            Key.Down => "\x0A",
            Key.Up => "\x0B",
            Key.Right => "\x0C",
            _ => null
        };

        if (mapped is not null)
        {
            sink.SendTextInput(mapped);
            e.Handled = true;
        }
    }
}
