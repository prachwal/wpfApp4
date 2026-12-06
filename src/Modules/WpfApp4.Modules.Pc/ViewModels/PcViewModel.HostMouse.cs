using WpfApp4.Behaviors;

namespace WpfApp4.ViewModels;

/// <summary>The host pointer over the screen drives the PS/2, Microsoft serial, or virtual absolute mouse (<see cref="HostMouseBehavior"/>).</summary>
public sealed partial class PcViewModel : IHostMouseSink
{
    private bool _hostLeft, _hostRight, _hostMiddle;
    private double _hostRemainderX, _hostRemainderY;
    private ushort _lastAbsX, _lastAbsY;

    public bool HostMouseActive => _session.HasVirtMouse || _session.HasSerialMouse || _session.HasPs2Mouse;

    public bool HostMouseUsesAbsolute => _session.HasVirtMouse;

    public void HostMouseSync(double x, double y)
    {
        _hostRemainderX = _hostRemainderY = 0;
    }

    public void HostMouseMove(double deltaX, double deltaY)
    {
        _hostRemainderX += deltaX;
        _hostRemainderY += deltaY;
        int dx = (int)Math.Truncate(_hostRemainderX);
        int dy = (int)Math.Truncate(_hostRemainderY);
        _hostRemainderX -= dx;
        _hostRemainderY -= dy;
        if (dx != 0 || dy != 0)
        {
            _ = _session.MoveMouse(dx, dy, _hostLeft, _hostRight, _hostMiddle);
        }
    }

    public void HostMouseButtons(bool left, bool right) => HostMouseButtons(left, right, middle: false);

    public void HostMouseButtons(bool left, bool right, bool middle)
    {
        (_hostLeft, _hostRight, _hostMiddle) = (left, right, middle);
        if (_session.HasVirtMouse)
        {
            _ = _session.SetAbsoluteMouse(_lastAbsX, _lastAbsY, left, right, middle);
            return;
        }

        _ = _session.MoveMouse(0, 0, left, right, middle);
    }

    public void HostMouseAbsolute(ushort x, ushort y, bool left, bool right, bool middle)
    {
        (_lastAbsX, _lastAbsY) = (x, y);
        (_hostLeft, _hostRight, _hostMiddle) = (left, right, middle);
        _ = _session.SetAbsoluteMouse(x, y, left, right, middle);
    }
}
