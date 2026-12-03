using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfApp4.Emu.ChipDemos;

namespace WpfApp4.Modules.ChipDemos.Services;

/// <summary>Turns a demo frame into a WPF image. The image is stretched by the frame's pixel aspect, so it looks as on a 4:3 screen.</summary>
public static class DemoFrameBitmap
{
    public static ImageSource Create(DemoFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        // ARGB uint (0xAARRGGBB) on a little-endian machine is the byte order Bgra32 expects, so the pixels are copied as they are.
        BitmapSource source = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null,
            MemoryMarshal.AsBytes(frame.Pixels.AsSpan()).ToArray(), frame.Width * sizeof(uint));
        source.Freeze();
        if (Math.Abs(frame.PixelAspect - 1.0) < 0.0001)
        {
            return source;
        }

        double scaleX = frame.PixelAspect >= 1.0 ? frame.PixelAspect : 1.0;
        double scaleY = frame.PixelAspect >= 1.0 ? 1.0 : 1.0 / frame.PixelAspect;
        TransformedBitmap scaled = new(source, new ScaleTransform(scaleX, scaleY));
        scaled.Freeze();
        return scaled;
    }
}
