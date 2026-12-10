using System.Windows.Input;
using WpfApp4.Behaviors;
using WpfApp4.Modules.Amiga.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Amiga;

/// <summary>Host keys go to the A500 keyboard; the host pointer over the screen moves the port 1 mouse.</summary>
public sealed partial class AmigaViewModel : IConsoleKeyHandler, IHostMouseSink, IEmulatorPointerInput
{
    private bool _hostLeft, _hostRight;
    private double _hostRemainderX, _hostRemainderY;

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        if (!IsRunning || (key == Key.Enter && (modifiers & ModifierKeys.Alt) != 0)) return false; // Alt+Enter: full screen
        if (AmigaKeyMap.RawCode(key) is not { } code) return false;
        _session.SetKey(code, down: true);
        return true;
    }

    public void HandleKeyUp(Key key)
    {
        if (AmigaKeyMap.RawCode(key) is { } code) _session.SetKey(code, down: false);
    }

    public void ReleaseKeys() => _session.ReleaseKeys();

    public bool HostMouseActive => IsRunning;

    // Only once the guest pointer is drawn: before that (boot, no pointer yet) the host pointer stays visible.
    public bool HostMouseHidesCursor => _session.GuestPointerDrawn;

    // The mouse is relative, so the guest pointer drifts from the host one whenever the host pointer leaves the picture or the guest
    // pointer is stopped at a screen edge: on entry it is brought under the host pointer (as on the Atari ST).
    public void HostMouseSync(double x, double y)
    {
        _hostRemainderX = _hostRemainderY = 0;
        if (!_hostLeft && !_hostRight) _session.PointMouseAt(x, y); // homing with a held button would drag
    }

    public void HostMouseMove(double deltaX, double deltaY)
    {
        // One count per frame pixel: Intuition counts in HiRes interlaced pixels (measured in Workbench 1.3: 100 counts
        // move the pointer 100 pixels of the 640x512 frame). A game that reads JOY0DAT itself applies its own scale.
        // ponytail: the 8-bit counters wrap past 127 counts per frame; queue the motion if fast flicks jump back.
        _hostRemainderX += deltaX;
        _hostRemainderY += deltaY;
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

    public bool SetMouse(int deltaX, int deltaY, bool leftButton) => IsPoweredOn && _session.SetMouse(deltaX, deltaY, leftButton);

    public bool SetLightPen(int x, int y, bool pressed) => false;
}
