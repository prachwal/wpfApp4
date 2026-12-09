using WpfApp4.Behaviors;

namespace WpfApp4.Modules.Macintosh;

public sealed partial class MacintoshViewModel : IHostMouseSink
{
    private double _mouseRemainderX;
    private double _mouseRemainderY;
    private bool _leftButton;

    public bool HostMouseActive => IsRunning;
    public bool HostMouseHidesCursor => _session.HasRom;

    public void HostMouseSync(double x, double y) => _mouseRemainderX = _mouseRemainderY = 0;

    public void HostMouseMove(double deltaX, double deltaY)
    {
        _mouseRemainderX += deltaX;
        _mouseRemainderY += deltaY;
        int dx = (int)Math.Truncate(_mouseRemainderX);
        int dy = (int)Math.Truncate(_mouseRemainderY);
        _mouseRemainderX -= dx;
        _mouseRemainderY -= dy;
        if (dx != 0 || dy != 0) _ = _session.SetMouse(dx, dy, _leftButton);
    }

    public void HostMouseButtons(bool left, bool right)
    {
        _leftButton = left;
        _ = _session.SetMouse(0, 0, left);
    }
}
