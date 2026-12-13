namespace WpfApp4.Emu.Machines.AppleLisa;

/// <summary>
/// Moves the boot ROM's pointer to a screen position with the only input the hardware has: relative mouse packets, which
/// the ROM scales itself ($FE2F2C). One packet is at most 127 counts per axis and the fast branch multiplies horizontal
/// motion by 1.5, so a distant target needs several packets; the position is read back from $486/$488 once a frame and
/// the next packet is aimed at what is still missing. Packets are only queued while the COPS queue is empty and one frame
/// after the last one, because a packet the ROM has not applied yet would be counted twice. It gives up after
/// <see cref="TimeoutFrames"/> frames.
/// </summary>
public sealed class LisaPointerServo
{
    public const int Width = AppleLisaProfile.Width, Height = AppleLisaProfile.Height;
    public const int TimeoutFrames = 240;
    private const int SettleFrames = 2; // frames to wait after a packet before the ROM's own position is believed so it has run its apply routine
    private const int StallLimit = 3; // consecutive non-zero packets with zero cursor movement -> guest is no longer updating $486/$488
    private int _frames, _settle, _lastSentX, _lastSentY, _stalledPackets;
    private bool _awaitingMove;

    public bool Active { get; private set; }
    public bool Reached { get; private set; }
    public bool TimedOut { get; private set; }
    public bool Stalled { get; private set; }
    public int TargetX { get; private set; }
    public int TargetY { get; private set; }

    /// <summary>Starts a move; a target outside the screen is clamped to it.</summary>
    public void MoveTo(int x, int y)
    {
        TargetX = Math.Clamp(x, 0, Width - 1); TargetY = Math.Clamp(y, 0, Height - 1);
        Active = true; Reached = TimedOut = Stalled = false; _frames = 0; _settle = 0; _stalledPackets = 0; _awaitingMove = false;
    }

    /// <summary>
    /// Follows the host pointer: a target while the loop runs only replaces the goal, so the wait after the last packet is
    /// kept and the ROM is not fed packets it has not applied yet. The same target again changes nothing.
    /// </summary>
    public void Follow(int x, int y)
    {
        int targetX = Math.Clamp(x, 0, Width - 1), targetY = Math.Clamp(y, 0, Height - 1);
        if (Active && targetX == TargetX && targetY == TargetY) return;
        bool restart = !Active;
        TargetX = targetX; TargetY = targetY;
        Active = true; Reached = TimedOut = Stalled = false;
        if (restart) { _frames = 0; _settle = 0; _stalledPackets = 0; _awaitingMove = false; }
    }

    public void Cancel() { Active = false; }

    /// <summary>
    /// One frame: <paramref name="pending"/> is true while the COPS still holds bytes or a CA1 pulse for the ROM. Returns
    /// true with the packet to queue; <paramref name="threshold"/> is the ROM's combined-motion threshold from $48E.
    /// </summary>
    public bool Step(int currentX, int currentY, int threshold, bool pending, out int deltaX, out int deltaY)
    {
        deltaX = deltaY = 0;
        if (!Active || pending) return false;
        if (++_frames > TimeoutFrames) { Active = false; TimedOut = true; return false; }
        if (_settle > 0) { _settle--; return false; }
        if (_awaitingMove)
        {
            _awaitingMove = false;
            if (currentX == _lastSentX && currentY == _lastSentY)
            {
                if (++_stalledPackets >= StallLimit) { Active = false; TimedOut = true; Stalled = true; return false; }
            }
            else
            {
                _stalledPackets = 0;
            }
        }
        int errorX = TargetX - currentX, errorY = TargetY - currentY;
        if (errorX == 0 && errorY == 0) { Active = false; Reached = true; return false; }
        (deltaX, deltaY) = LisaMouse.DeltasFor(errorX, errorY, threshold);
        if (deltaX == 0 && deltaY == 0) { Active = false; TimedOut = true; return false; } // the ROM's scaling cannot get closer
        _lastSentX = currentX; _lastSentY = currentY; _awaitingMove = true;
        _settle = SettleFrames;
        return true;
    }
}
