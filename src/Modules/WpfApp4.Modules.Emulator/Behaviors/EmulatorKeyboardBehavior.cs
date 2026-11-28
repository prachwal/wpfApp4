using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using WpfApp4.Services;

namespace WpfApp4.Modules.Emulator.Behaviors;

public interface IEmulatorKeyboardSink
{
    void SendTextInput(string text);
    void SendSpecialKey(byte petsciiCode);
    void SendRestoreKey();
}

/// <summary>
/// Attached WPF behavior that gives the C64 CRT display keyboard focus on load/click
/// and forwards physical keyboard keystrokes (printable ASCII + PETSCII special keys)
/// directly to the emulated C64 keyboard matrix without code-behind logic.
/// </summary>
public static class EmulatorKeyboardBehavior
{
    public static readonly DependencyProperty SinkProperty = DependencyProperty.RegisterAttached(
        "Sink",
        typeof(IEmulatorKeyboardSink),
        typeof(EmulatorKeyboardBehavior),
        new PropertyMetadata(null, OnSinkChanged));

    public static IEmulatorKeyboardSink? GetSink(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (IEmulatorKeyboardSink?)obj.GetValue(SinkProperty);
    }

    public static void SetSink(DependencyObject obj, IEmulatorKeyboardSink? value)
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
            element.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(element));
        }
    }

    private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            Keyboard.Focus(element);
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
        // Let Ctrl+... / Alt+... global app shortcuts pass through untouched
        if ((mods & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
        {
            return;
        }

        bool shift = (mods & ModifierKeys.Shift) != 0;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.PageUp)
        {
            sink.SendRestoreKey();
            e.Handled = true;
            return;
        }

        byte? special = key switch
        {
            Key.Enter => 0x0D,
            Key.Space => 0x20,
            Key.Back => shift ? (byte)0x94 : (byte)0x14,
            Key.Delete => 0x14,
            Key.Insert => 0x94,
            Key.Escape => 0x03, // RUN/STOP
            Key.Home => shift ? (byte)0x93 : (byte)0x13, // CLR / HOME
            Key.Up => 0x91,
            Key.Down => 0x11,
            Key.Left => 0x9D,
            Key.Right => 0x1D,
            Key.F1 => shift ? (byte)0x89 : (byte)0x85,
            Key.F2 => 0x89,
            Key.F3 => shift ? (byte)0x8A : (byte)0x86,
            Key.F4 => 0x8A,
            Key.F5 => shift ? (byte)0x8B : (byte)0x87,
            Key.F6 => 0x8B,
            Key.F7 => shift ? (byte)0x8C : (byte)0x88,
            Key.F8 => 0x8C,
            _ => null
        };

        if (special is { } code)
        {
            sink.SendSpecialKey(code);
            e.Handled = true;
        }
    }
}
