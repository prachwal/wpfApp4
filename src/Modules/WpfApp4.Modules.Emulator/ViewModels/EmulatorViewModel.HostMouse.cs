using System.Windows.Media.Imaging;
using WpfApp4.Behaviors;
using WpfApp4.Emu.Machines.C64;

namespace WpfApp4.ViewModels;

public sealed partial class EmulatorViewModel : IHostMouseSink
{
    private readonly C64MouseDeltaMapper _mouseDelta = new();
    private bool _hostLeft;
    private bool _hostMouseAttached, _hostPenAttached;
    private int _penX, _penY;

    private void ResetHostPointerOnDeviceChange()
    {
        if (_hostMouseAttached == _session.MouseAttached && _hostPenAttached == _session.LightPenAttached) return;
        (_hostMouseAttached, _hostPenAttached) = (_session.MouseAttached, _session.LightPenAttached);
        _hostLeft = false;
        _mouseDelta.Reset();
        if (_hostMouseAttached) _ = _session.MoveMouse(0, 0, false);
    }

    public bool HostMouseActive => _session.MouseAttached || _session.LightPenAttached;
    public bool HostMouseUsesAbsolute => _session.LightPenAttached;

    public void HostMouseSync(double x, double y) => _mouseDelta.Reset();

    public void HostMouseMove(double deltaX, double deltaY)
    {
        (int x, int y) = _mouseDelta.Add(deltaX, deltaY);
        if (x != 0 || y != 0) _ = _session.MoveMouse(x, y, _hostLeft);
    }

    public void HostMouseButtons(bool left, bool right)
    {
        _hostLeft = left;
        if (_session.LightPenAttached) _ = _session.SetLightPen(_penX, _penY, left);
        else _ = _session.MoveMouse(0, 0, left);
    }

    public void HostMouseAbsolute(ushort x, ushort y, bool left, bool right, bool middle)
    {
        if (ScreenImage is not BitmapSource image) return;
        _penX = ToPicturePixel(x, image.PixelWidth);
        _penY = ToPicturePixel(y, image.PixelHeight);
        _hostLeft = left;
        _ = _session.SetLightPen(_penX, _penY, left);
    }

    internal static int ToPicturePixel(ushort position, int size) =>
        Math.Clamp((int)Math.Round(position * (double)size / ushort.MaxValue), 0, size - 1);
}
