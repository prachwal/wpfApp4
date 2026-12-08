using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfApp4.Behaviors;

/// <summary>A machine with a relative mouse (the PC's PS/2 or Microsoft serial mouse) that follows the host pointer over the screen image.</summary>
public interface IHostMouseSink
{
    /// <summary>False while the machine has no mouse, so the pointer is left alone.</summary>
    bool HostMouseActive { get; }

    /// <summary>True hides the host arrow over the picture, for a machine whose own pointer follows it.</summary>
    bool HostMouseHidesCursor => false;

    /// <summary>The pointer entered the picture at this position in picture pixels: bring the guest cursor there.</summary>
    void HostMouseSync(double x, double y);

    /// <summary>Pointer motion in picture pixels.</summary>
    void HostMouseMove(double deltaX, double deltaY);

    void HostMouseButtons(bool left, bool right);

    void HostMouseButtons(bool left, bool right, bool middle) => HostMouseButtons(left, right);

    /// <summary>True when the sink consumes normalized absolute coordinates (0..65535) via <see cref="HostMouseAbsolute"/>.</summary>
    bool HostMouseUsesAbsolute => false;

    /// <summary>Pointer update with normalized absolute coordinates (0..65535) and button states.</summary>
    void HostMouseAbsolute(ushort x, ushort y, bool left, bool right, bool middle) { }
}

/// <summary>
/// Maps the host pointer over the screen <see cref="Image"/> to a machine's mouse: tracks relative motion over the rendered picture
/// rectangle (accounting for DIP aspect ratio, stretch mode, and letterbox/pillarbox margins), forwards Left/Right/Middle buttons,
/// ensures keyboard focus stays on the nearest focusable ancestor on click, and releases stuck buttons on lost capture or unload.
/// </summary>
public static class HostMouseBehavior
{
    public static readonly DependencyProperty SinkProperty = DependencyProperty.RegisterAttached(
        "Sink", typeof(IHostMouseSink), typeof(HostMouseBehavior), new PropertyMetadata(null, OnSinkChanged));

    public static IHostMouseSink? GetSink(DependencyObject obj) => (IHostMouseSink?)obj?.GetValue(SinkProperty);

    public static void SetSink(DependencyObject obj, IHostMouseSink? value) => obj?.SetValue(SinkProperty, value);

    // Last pointer position over the image; absent until the pointer entered it.
    private static readonly DependencyProperty LastProperty = DependencyProperty.RegisterAttached(
        "Last", typeof(Point?), typeof(HostMouseBehavior));

    public static bool TryMapHostToPicture(
        double actualWidth, double actualHeight,
        double sourceDipWidth, double sourceDipHeight,
        int pixelWidth, int pixelHeight,
        Stretch stretch,
        Point host,
        out Point picture,
        out double scaleX,
        out double scaleY,
        out bool insidePicture)
    {
        if (!(actualWidth > 0 && actualHeight > 0 && sourceDipWidth > 0 && sourceDipHeight > 0 && pixelWidth > 0 && pixelHeight > 0))
        {
            picture = default;
            scaleX = 0;
            scaleY = 0;
            insidePicture = false;
            return false;
        }

        double renderedW;
        double renderedH;
        double marginX;
        double marginY;

        switch (stretch)
        {
            case Stretch.Fill:
                renderedW = actualWidth;
                renderedH = actualHeight;
                marginX = 0;
                marginY = 0;
                break;

            case Stretch.None:
                renderedW = sourceDipWidth;
                renderedH = sourceDipHeight;
                marginX = (actualWidth - renderedW) / 2;
                marginY = (actualHeight - renderedH) / 2;
                break;

            case Stretch.UniformToFill:
                double fillScale = Math.Max(actualWidth / sourceDipWidth, actualHeight / sourceDipHeight);
                renderedW = sourceDipWidth * fillScale;
                renderedH = sourceDipHeight * fillScale;
                marginX = (actualWidth - renderedW) / 2;
                marginY = (actualHeight - renderedH) / 2;
                break;

            case Stretch.Uniform:
            default:
                double dipScale = Math.Min(actualWidth / sourceDipWidth, actualHeight / sourceDipHeight);
                renderedW = sourceDipWidth * dipScale;
                renderedH = sourceDipHeight * dipScale;
                marginX = (actualWidth - renderedW) / 2;
                marginY = (actualHeight - renderedH) / 2;
                break;
        }

        scaleX = renderedW / pixelWidth;
        scaleY = renderedH / pixelHeight;
        picture = new Point((host.X - marginX) / scaleX, (host.Y - marginY) / scaleY);
        insidePicture = host.X >= marginX && host.X <= marginX + renderedW
                     && host.Y >= marginY && host.Y <= marginY + renderedH;
        return true;
    }

    /// <summary>Maps picture pixel coordinates into normalized 16-bit absolute coordinates (0..65535).</summary>
    public static (ushort X, ushort Y) MapPictureToAbsolute(Point picture, int pixelWidth, int pixelHeight)
    {
        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            return (0, 0);
        }

        double u = Math.Clamp(picture.X / pixelWidth, 0.0, 1.0);
        double v = Math.Clamp(picture.Y / pixelHeight, 0.0, 1.0);
        return ((ushort)Math.Round(u * 65535.0), (ushort)Math.Round(v * 65535.0));
    }

    private static void OnSinkChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image) return;
        image.MouseEnter -= OnEnter;
        image.MouseLeave -= OnLeave;
        image.MouseMove -= OnMove;
        image.MouseDown -= OnButton;
        image.MouseUp -= OnButton;
        image.LostMouseCapture -= OnLostCapture;
        image.Unloaded -= OnUnloaded;
        if (e.NewValue is null)
        {
            image.ClearValue(LastProperty);
            image.Cursor = null;
            return;
        }

        image.MouseEnter += OnEnter;
        image.MouseLeave += OnLeave;
        image.MouseMove += OnMove;
        image.MouseDown += OnButton;
        image.MouseUp += OnButton;
        image.LostMouseCapture += OnLostCapture;
        image.Unloaded += OnUnloaded;
    }

    /// <summary>Host position to picture pixels: accounts for DIP aspect ratio, stretch mode, and letterbox/pillarbox margins.</summary>
    private static bool TryToPicture(
        Image image, Point host, out Point picture, out double scaleX, out double scaleY, out bool insidePicture, out int pixelWidth, out int pixelHeight)
    {
        if (image.Source is not BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } source)
        {
            picture = default;
            scaleX = 0;
            scaleY = 0;
            insidePicture = false;
            pixelWidth = 0;
            pixelHeight = 0;
            return false;
        }

        pixelWidth = source.PixelWidth;
        pixelHeight = source.PixelHeight;
        return TryMapHostToPicture(
            image.ActualWidth,
            image.ActualHeight,
            source.Width,
            source.Height,
            pixelWidth,
            pixelHeight,
            image.Stretch,
            host,
            out picture,
            out scaleX,
            out scaleY,
            out insidePicture);
    }

    private static IHostMouseSink? ActiveSink(Image image) =>
        GetSink(image) is { HostMouseActive: true } sink ? sink : null;

    private static Cursor? CursorFor(IHostMouseSink? sink) =>
        sink is null ? null : sink.HostMouseHidesCursor ? Cursors.None : Cursors.Arrow;

    private static void FocusNearestFocusableAncestor(DependencyObject element)
    {
        for (DependencyObject? current = VisualTreeHelper.GetParent(element);
             current is Visual;
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement { Focusable: true } focusable)
            {
                _ = Keyboard.Focus(focusable);
                return;
            }
        }
    }

    private static void OnEnter(object sender, MouseEventArgs e)
    {
        var image = (Image)sender;
        var sink = ActiveSink(image);
        image.Cursor = CursorFor(sink);
        var position = e.GetPosition(image);
        if (sink is null || !TryToPicture(image, position, out var picture, out _, out _, out bool insidePicture, out int pixelWidth, out int pixelHeight) || !insidePicture)
        {
            return;
        }

        image.SetValue(LastProperty, position);
        if (sink.HostMouseUsesAbsolute)
        {
            var (absX, absY) = MapPictureToAbsolute(picture, pixelWidth, pixelHeight);
            sink.HostMouseAbsolute(
                absX,
                absY,
                e.LeftButton == MouseButtonState.Pressed,
                e.RightButton == MouseButtonState.Pressed,
                e.MiddleButton == MouseButtonState.Pressed);
            return;
        }

        sink.HostMouseSync(picture.X, picture.Y);
    }

    private static void OnLeave(object sender, MouseEventArgs e)
    {
        var image = (Image)sender;
        if (!image.IsMouseCaptured) image.ClearValue(LastProperty);
    }

    private static void OnMove(object sender, MouseEventArgs e)
    {
        var image = (Image)sender;
        var sink = ActiveSink(image);
        image.Cursor = CursorFor(sink);
        if (sink is null) return;

        var position = e.GetPosition(image);
        if (!TryToPicture(image, position, out var picture, out double scaleX, out double scaleY, out bool insidePicture, out int pixelWidth, out int pixelHeight))
        {
            return;
        }

        if (!insidePicture && !image.IsMouseCaptured)
        {
            image.ClearValue(LastProperty);
            return;
        }

        if (sink.HostMouseUsesAbsolute)
        {
            var (absX, absY) = MapPictureToAbsolute(picture, pixelWidth, pixelHeight);
            sink.HostMouseAbsolute(
                absX,
                absY,
                e.LeftButton == MouseButtonState.Pressed,
                e.RightButton == MouseButtonState.Pressed,
                e.MiddleButton == MouseButtonState.Pressed);
            image.SetValue(LastProperty, position);
            return;
        }

        if (image.GetValue(LastProperty) is Point last)
        {
            sink.HostMouseMove((position.X - last.X) / scaleX, (position.Y - last.Y) / scaleY);
        }
        else
        {
            sink.HostMouseSync(picture.X, picture.Y); // the pointer is back without an Enter (the capture ended outside)
        }

        image.SetValue(LastProperty, position);
    }

    private static void OnButton(object sender, MouseButtonEventArgs e)
    {
        var image = (Image)sender;
        if (ActiveSink(image) is not { } sink
            || e.ChangedButton is not (MouseButton.Left or MouseButton.Right or MouseButton.Middle))
        {
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            FocusNearestFocusableAncestor(image);
        }

        bool left = e.LeftButton == MouseButtonState.Pressed;
        bool right = e.RightButton == MouseButtonState.Pressed;
        bool middle = e.MiddleButton == MouseButtonState.Pressed;
        if (sink.HostMouseUsesAbsolute
            && TryToPicture(image, e.GetPosition(image), out var picture, out _, out _, out _, out int pixelWidth, out int pixelHeight))
        {
            var (absX, absY) = MapPictureToAbsolute(picture, pixelWidth, pixelHeight);
            sink.HostMouseAbsolute(absX, absY, left, right, middle);
        }
        else
        {
            sink.HostMouseButtons(left, right, middle);
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            _ = image.CaptureMouse();
        }
        else if (e.LeftButton == MouseButtonState.Released
              && e.RightButton == MouseButtonState.Released
              && e.MiddleButton == MouseButtonState.Released)
        {
            image.ReleaseMouseCapture();
        }

        e.Handled = true;
    }

    private static void OnLostCapture(object sender, MouseEventArgs e)
    {
        var image = (Image)sender;
        // After an ordinary click the pointer is still here: keep tracking, so the next motion is not lost and
        // a sink that homes its pointer on HostMouseSync does not do so after every click.
        if (!image.IsMouseOver) image.ClearValue(LastProperty);
        if (ActiveSink(image) is { } sink)
        {
            sink.HostMouseButtons(false, false, false);
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        var image = (Image)sender;
        image.ClearValue(LastProperty);
        if (ActiveSink(image) is { } sink)
        {
            sink.HostMouseButtons(false, false, false);
        }

        if (image.IsMouseCaptured)
        {
            image.ReleaseMouseCapture();
        }
    }
}
