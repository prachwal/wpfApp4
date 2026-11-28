using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using WpfApp4.Services;
using WpfApp4.Emu.Machines.Atari800;

namespace WpfApp4.Modules.Atari800.Behaviors;

public interface IAtariKeyboardSink
{
    void SendTextInput(string text);

    void SetKeyCode(byte? keyCode, bool shift = false, bool control = false);

    void SetBreak(bool pressed);
}

/// <summary>
/// Attached WPF behavior that focuses the Atari 800/800XL CRT display on load/click and forwards
/// physical keyboard text and special keys (arrows, Return, Backspace, Escape, Break) to POKEY.
/// </summary>
public static class AtariKeyboardBehavior
{
    // Letter/digit key currently held as a Ctrl chord; its release must clear POKEY, plain typing must not.
    private static Key _heldControlKey = Key.None;

    public static readonly DependencyProperty SinkProperty = DependencyProperty.RegisterAttached(
        "Sink",
        typeof(IAtariKeyboardSink),
        typeof(AtariKeyboardBehavior),
        new PropertyMetadata(null, OnSinkChanged));

    public static IAtariKeyboardSink? GetSink(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (IAtariKeyboardSink?)obj.GetValue(SinkProperty);
    }

    public static void SetSink(DependencyObject obj, IAtariKeyboardSink? value)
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
        if (key == Key.Pause)
        {
            sink.SetBreak(true);
            e.Handled = true;
            return;
        }

        if (TryMapSpecialKey(key, (mods & ModifierKeys.Shift) != 0, (mods & ModifierKeys.Control) != 0, out byte keyCode, out bool shift, out bool ctrl))
        {
            sink.SetKeyCode(keyCode, shift, ctrl);
            e.Handled = true;
            return;
        }

        if ((mods & ModifierKeys.Control) != 0)
        {
            if (TryMapControlChord(key, out byte chordCode))
            {
                sink.SetKeyCode(chordCode, (mods & ModifierKeys.Shift) != 0, control: true);
                _heldControlKey = key;
                e.Handled = true;
            }

            return;
        }

        string? mapped = key switch
        {
            Key.Enter => "\r",
            Key.Space => " ",
            Key.Back => "\b",
            Key.Tab => "\t",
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
        if (key == Key.Pause)
        {
            sink.SetBreak(false);
            e.Handled = true;
            return;
        }

        if (TryMapSpecialKey(key, false, false, out _, out _, out _))
        {
            sink.SetKeyCode(null);
            e.Handled = true;
            return;
        }

        if (_heldControlKey != Key.None && key == _heldControlKey)
        {
            _heldControlKey = Key.None;
            sink.SetKeyCode(null);
            e.Handled = true;
        }
    }

    private static void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not DependencyObject d || GetSink(d) is not { } sink)
        {
            return;
        }

        _heldControlKey = Key.None;
        sink.SetBreak(false);
        sink.SetKeyCode(null);
    }

    /// <summary>Maps Ctrl+letter (except K, the app command palette) and Ctrl+digit to an Atari key code.</summary>
    public static bool TryMapControlChord(Key key, out byte keyCode)
    {
        keyCode = 0;
        bool letter = key is >= Key.A and <= Key.Z && key != Key.K;
        bool digit = key is >= Key.D0 and <= Key.D9;
        if (!letter && !digit)
        {
            return false;
        }

        char ch = letter ? (char)('A' + (key - Key.A)) : (char)('0' + (key - Key.D0));
        return Atari800Keyboard.TryMapAscii(ch, out keyCode, out _);
    }

    private static bool TryMapSpecialKey(
        Key key,
        bool shiftHeld,
        bool ctrlHeld,
        out byte keyCode,
        out bool shift,
        out bool control)
    {
        shift = shiftHeld;
        control = ctrlHeld;
        switch (key)
        {
            case Key.Escape:
                keyCode = 0x1C;
                return true;
            case Key.Up:
                keyCode = 0x0E;
                control = true;
                return true;
            case Key.Down:
                keyCode = 0x0F;
                control = true;
                return true;
            case Key.Left:
                keyCode = 0x06;
                control = true;
                return true;
            case Key.Right:
                keyCode = 0x07;
                control = true;
                return true;
            case Key.Delete:
                keyCode = 0x34;
                return true;
            default:
                keyCode = 0;
                return false;
        }
    }
}
