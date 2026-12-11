using WpfApp4.Behaviors;
using WpfApp4.Services;

namespace WpfApp4.Modules.Macintosh;

public sealed partial class MacintoshViewModel : IHostMouseSink, IEmulatorPointerInput, IEmulatorPointerPosition
{
    private double _mouseRemainderX;
    private double _mouseRemainderY;
    private bool _leftButton;
    private double _hostX, _hostY; // the host pointer in guest pixels, kept from the entry point and the motion since

    private const int PictureWidth = 512, PictureHeight = 342;

    public bool HostMouseActive => IsRunning;
    public bool HostMouseHidesCursor => _session.HasRom;

    /// <summary>The pointer entered the picture: the guest pointer is steered to the same spot (not with a button held, that would drag).</summary>
    public void HostMouseSync(double x, double y)
    {
        _mouseRemainderX = _mouseRemainderY = 0;
        _hostX = Math.Clamp(x, 0, PictureWidth - 1); _hostY = Math.Clamp(y, 0, PictureHeight - 1);
        if (!_leftButton) _ = _session.FollowPointer((int)Math.Round(_hostX), (int)Math.Round(_hostY));
    }

    /// <summary>
    /// The System scales fast mouse motion, so counts alone drift away from the host pointer. While it keeps a pointer the guest pointer is
    /// steered to the host position; before that (boot) and without a ROM the motion goes in as counts.
    /// </summary>
    public void HostMouseMove(double deltaX, double deltaY)
    {
        _hostX = Math.Clamp(_hostX + deltaX, 0, PictureWidth - 1); _hostY = Math.Clamp(_hostY + deltaY, 0, PictureHeight - 1);
        if (_session.FollowPointer((int)Math.Round(_hostX), (int)Math.Round(_hostY))) { _mouseRemainderX = _mouseRemainderY = 0; return; }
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
