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

    // The mouse is relative: there is no guest position to bring under the host pointer.
    public void HostMouseSync(double x, double y) => _hostRemainderX = _hostRemainderY = 0;

    public void HostMouseMove(double deltaX, double deltaY)
    {
        _hostRemainderX += deltaX / 2; // one count per LoRes pixel: two picture columns, one line
        _hostRemainderY += deltaY / 2; // one count per picture line: two frame rows (the frame is 640x512)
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
