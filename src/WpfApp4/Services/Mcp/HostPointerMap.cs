using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfApp4.Services;
using Image = System.Windows.Controls.Image;
using Point = System.Windows.Point;

namespace WpfApp4.Services.Mcp;

/// <summary>
/// Maps between the Windows pointer (screen pixels) and an emulated machine's pointer (the guest's pixels) using the rectangle
/// of the machine's picture on the Windows desktop. Runs on the UI thread. The picture is the element
/// <c>MachineScreenImage</c> whose DataContext is the machine's view model; when the machine's page is not shown there is no
/// rectangle and no mapping.
/// </summary>
internal static class HostPointerMap
{
    private const string PictureAutomationId = "MachineScreenImage";

    /// <summary>The picture's rectangle on the Windows desktop (device pixels), or null while it is not on screen.</summary>
    internal static (double Left, double Top, double Width, double Height)? Picture(object controller)
    {
        if (FindPicture(controller) is not { IsVisible: true } image || image.ActualWidth <= 0 || image.ActualHeight <= 0) return null;
        Point topLeft = image.PointToScreen(new Point(0, 0)), bottomRight = image.PointToScreen(new Point(image.ActualWidth, image.ActualHeight));
        return (topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    [DllImport("user32.dll", EntryPoint = "GetCursorPos")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    /// <summary>The Windows pointer on the desktop in device pixels (read from the system, so it is right when the pointer is over another program).</summary>
    internal static Point? WindowsCursor() => GetCursorPos(out NativePoint p) ? new Point(p.X, p.Y) : null;

    /// <summary>Windows desktop pixel to a guest pixel; false outside the picture or while it is not shown.</summary>
    internal static bool TryHostToGuest(object controller, double hostX, double hostY, int guestWidth, int guestHeight, out int x, out int y)
    {
        x = y = 0;
        if (Picture(controller) is not { } p) return false;
        double fx = (hostX - p.Left) / p.Width, fy = (hostY - p.Top) / p.Height;
        if (fx < 0 || fy < 0 || fx >= 1 || fy >= 1) return false;
        x = (int)(fx * guestWidth); y = (int)(fy * guestHeight);
        return true;
    }

    /// <summary>The Windows desktop pixel at the middle of a guest pixel, or null while the picture is not shown.</summary>
    internal static (double X, double Y)? GuestToHost(object controller, int x, int y, int guestWidth, int guestHeight)
    {
        if (Picture(controller) is not { } p) return null;
        return (p.Left + (x + 0.5) / guestWidth * p.Width, p.Top + (y + 0.5) / guestHeight * p.Height);
    }

    /// <summary>What the MCP reports next to the guest position: the picture rectangle, the Windows pointer and both mappings.</summary>
    internal static object? Describe(object controller, EmulatorPointerPosition guest)
    {
        if (Picture(controller) is not { } p) return new { pictureShown = false };
        Point? cursor = WindowsCursor();
        bool over = cursor is { } c && TryHostToGuest(controller, c.X, c.Y, guest.ScreenWidth, guest.ScreenHeight, out _, out _);
        int gx = 0, gy = 0;
        if (cursor is { } cur) _ = TryHostToGuest(controller, cur.X, cur.Y, guest.ScreenWidth, guest.ScreenHeight, out gx, out gy);
        var guestOnHost = guest.Valid ? GuestToHost(controller, guest.X, guest.Y, guest.ScreenWidth, guest.ScreenHeight) : null;
        return new
        {
            pictureShown = true,
            picture = new { left = p.Left, top = p.Top, width = p.Width, height = p.Height },
            scaleX = p.Width / guest.ScreenWidth,
            scaleY = p.Height / guest.ScreenHeight,
            windowsCursor = cursor is { } w ? new { x = w.X, y = w.Y } : null,
            windowsCursorOverPicture = over,
            windowsCursorAsGuest = over ? new { x = gx, y = gy } : null,
            guestPointerOnWindowsScreen = guestOnHost is { } g ? new { x = g.X, y = g.Y } : null,
        };
    }

    private static Image? FindPicture(object controller)
    {
        if (Application.Current is null) return null;
        foreach (Window window in Application.Current.Windows)
            if (Find(window, controller) is { } image) return image;
        return null;
    }

    private static Image? Find(DependencyObject node, object controller)
    {
        if (node is Image image && ReferenceEquals(image.DataContext, controller) && System.Windows.Automation.AutomationProperties.GetAutomationId(image) == PictureAutomationId) return image;
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(node); i < n; i++)
            if (Find(VisualTreeHelper.GetChild(node, i), controller) is { } found) return found;
        return null;
    }
}
