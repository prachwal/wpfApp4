using WpfApp4.Behaviors;
using WpfApp4.Services;

namespace WpfApp4.Modules.Macintosh;

public sealed partial class MacintoshViewModel : IHostMouseSink, IEmulatorPointerInput, IEmulatorPointerPosition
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

    /// <summary>MCP <c>set_mouse</c>: relative motion in host pixels (one count each) and the button, held until the next call. The Mac mouse is always fitted.</summary>
    public bool SetMouse(int deltaX, int deltaY, bool leftButton)
    {
        _leftButton = leftButton;
        return IsPoweredOn && _session.SetMouse(deltaX, deltaY, leftButton);
    }

    public bool SetLightPen(int x, int y, bool pressed) => false;

    public EmulatorPointerPosition GetPointerPosition() => _session.GetPointerPosition();

    public bool MovePointerTo(int x, int y, bool leftButton) { _leftButton = leftButton; return IsPoweredOn && _session.MovePointerTo(x, y, leftButton); }

    public void HostMouseButtons(bool left, bool right)
    {
        _leftButton = left;
        _ = _session.SetMouse(0, 0, left);
    }
}
