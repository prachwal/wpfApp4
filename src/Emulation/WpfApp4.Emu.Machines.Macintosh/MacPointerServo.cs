namespace WpfApp4.Emu.Machines.Macintosh;

/// <summary>
/// Moves the Macintosh pointer to a screen position with the one input the hardware has: relative mouse counts. The System
/// scales those (a motion above a threshold in one tick is doubled), so the position is read back every frame (the
/// <c>Mouse</c> low-memory point at $0830) and corrected until it is reached. Far from the target it sends 16 counts, near
/// it at most 4, which the System does not scale. It gives up after <see cref="TimeoutFrames"/> frames.
/// </summary>
public sealed class MacPointerServo
{
    public const int Width = MacVideoAudio.Width, Height = MacVideoAudio.Height;
    public const int TimeoutFrames = 600;
    private const int SettleFrames = 2; // frames to wait after a push before the position is believed (the System reads the mouse once a tick)
    private const int StableFrames = 3; // the position must stay on the target this long: the last edges may still be in the System's interrupt handler
    private int _frames, _cooldown, _stable;

    public bool Active { get; private set; }
    public bool Reached { get; private set; }
    public bool TimedOut { get; private set; }
    public int TargetX { get; private set; }
    public int TargetY { get; private set; }

    /// <summary>Starts a move; a target outside the screen is clamped to it.</summary>
    public void MoveTo(int x, int y)
    {
        TargetX = Math.Clamp(x, 0, Width - 1); TargetY = Math.Clamp(y, 0, Height - 1);
        Active = true; Reached = TimedOut = false; _frames = _cooldown = _stable = 0;
    }

    public void Cancel() { Active = false; }

    /// <summary>One frame: <paramref name="pending"/> is true while the mouse still has counts to deliver. Returns true with the counts to push.</summary>
    public bool Step(int currentX, int currentY, bool pending, out int deltaX, out int deltaY)
    {
        deltaX = deltaY = 0;
        if (!Active || pending) return false;
        if (++_frames > TimeoutFrames) { Active = false; TimedOut = true; return false; }
        if (_cooldown > 0) { _cooldown--; return false; }
        int ex = TargetX - currentX, ey = TargetY - currentY;
        if (ex == 0 && ey == 0)
        {
            if (++_stable >= StableFrames) { Active = false; Reached = true; }
            return false;
        }
        _stable = 0;
        deltaX = Pick(ex); deltaY = Pick(ey);
        _cooldown = SettleFrames;
        return true;
    }

    private static int Pick(int error)
    {
        int a = Math.Abs(error);
        int step = a > 40 ? 16 : Math.Min(a, 4);
        return error < 0 ? -step : step;
    }
}
