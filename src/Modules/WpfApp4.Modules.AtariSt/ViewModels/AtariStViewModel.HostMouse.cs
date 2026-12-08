using WpfApp4.Behaviors;

namespace WpfApp4.Modules.AtariSt;

/// <summary>The host pointer over the screen drives the ST's relative IKBD mouse (<see cref="HostMouseBehavior"/>).</summary>
public sealed partial class AtariStViewModel : IHostMouseSink
{
    private bool _hostLeft, _hostRight;
    private double _hostRemainderX, _hostRemainderY;

    public bool HostMouseActive => IsRunning;

    public bool HostMouseHidesCursor => true; // the guest pointer sits under the host one

    public void HostMouseSync(double x, double y)
    {
        _hostRemainderX = _hostRemainderY = 0;
        if (!_hostLeft && !_hostRight) _session.PointMouseAt(x, y); // homing with a held button would drag
    }

    public void HostMouseMove(double deltaX, double deltaY)
    {
        var scale = _session.MousePixelScale;
        _hostRemainderX += deltaX / scale.X;
        _hostRemainderY += deltaY / scale.Y;
        int dx = (int)Math.Truncate(_hostRemainderX);
        int dy = (int)Math.Truncate(_hostRemainderY);
        _hostRemainderX -= dx;
        _hostRemainderY -= dy;
        if (dx != 0 || dy != 0) _ = _session.SetMouse(dx, dy, _hostLeft, _hostRight);
    }

    public void HostMouseButtons(bool left, bool right)
    {
        (_hostLeft, _hostRight) = (left, right);
        _ = _session.SetMouse(0, 0, left, right);
    }
}
