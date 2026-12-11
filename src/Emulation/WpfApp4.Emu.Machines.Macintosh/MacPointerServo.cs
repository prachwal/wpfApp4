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
    private const int FollowSettleFrames = 1; // a host pointer that keeps moving needs the shortest wait; the loop corrects what is left
    private const int StableFrames = 3; // the position must stay on the target this long: the last edges may still be in the System's interrupt handler
    private int _frames, _cooldown, _stable, _settle = SettleFrames;
    private int _threshold = 4; // the largest count in one push the System passes on unscaled (it doubles larger ones); learned from what the pointer did
    private int _pushedX, _pushedY, _beforeX, _beforeY;

    public bool Active { get; private set; }
    public bool Reached { get; private set; }
    public bool TimedOut { get; private set; }
    public int TargetX { get; private set; }
    public int TargetY { get; private set; }

    /// <summary>Starts a move; a target outside the screen is clamped to it.</summary>
    public void MoveTo(int x, int y)
    {
        TargetX = Math.Clamp(x, 0, Width - 1); TargetY = Math.Clamp(y, 0, Height - 1);
        Active = true; Reached = TimedOut = false; _frames = _cooldown = _stable = 0; _settle = SettleFrames; _pushedX = _pushedY = 0;
    }

    /// <summary>
    /// Follows a host pointer: a new target while the loop is running changes only the target, so the wait after the last push
    /// is kept and the System is not fed counts faster than it reads them. The same target again changes nothing.
    /// </summary>
    public void Follow(int x, int y)
    {
        int targetX = Math.Clamp(x, 0, Width - 1), targetY = Math.Clamp(y, 0, Height - 1);
        if (Active && targetX == TargetX && targetY == TargetY) return;
        TargetX = targetX; TargetY = targetY;
        if (!Active) { _cooldown = 0; _pushedX = _pushedY = 0; }
        Active = true; Reached = TimedOut = false; _frames = _stable = 0; _settle = FollowSettleFrames;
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
        Learn(currentX, currentY);
        deltaX = Pick(ex); deltaY = Pick(ey);
        (_pushedX, _pushedY, _beforeX, _beforeY) = (deltaX, deltaY, currentX, currentY);
        _cooldown = _settle;
        return true;
    }

    /// <summary>Compares the last push with what the pointer did: moved exactly as sent = unscaled (so the threshold is at least that), exactly twice = scaled (so it is below).</summary>
    private void Learn(int currentX, int currentY)
    {
        LearnAxis(_pushedX, currentX - _beforeX);
        LearnAxis(_pushedY, currentY - _beforeY);
        _pushedX = _pushedY = 0;
    }

    private void LearnAxis(int pushed, int moved)
    {
        int sent = Math.Abs(pushed), got = Math.Abs(moved);
        if (sent == 0 || Math.Sign(pushed) != Math.Sign(moved)) return;
        if (got == sent) _threshold = Math.Max(_threshold, sent);
        else if (got == 2 * sent) _threshold = Math.Min(_threshold, sent - 1);
    }

    /// <summary>Counts for one axis: exact when the System does not scale them, half the distance (it doubles them) when far, at most 16.</summary>
    private int Pick(int error)
    {
        int a = Math.Abs(error);
        int step = a <= _threshold ? a : a >= 2 * (_threshold + 1) ? Math.Min(16, a / 2) : _threshold;
        return error < 0 ? -step : step;
    }
}
