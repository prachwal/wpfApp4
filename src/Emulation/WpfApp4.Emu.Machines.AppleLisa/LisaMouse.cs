namespace WpfApp4.Emu.Machines.AppleLisa;

/// <summary>
/// The pointing maths the boot ROM applies to a mouse packet, taken from its own code at $FE2F2C-$FE2FA8: the packet is
/// [$00, dx, dy] with both bytes sign-extended, the cursor words live at $486 (X) and $488 (Y) in low RAM (mirrored to
/// $496/$498 for the hit test), and pixel $48E holds a combined-motion threshold. Below or at the threshold the ROM moves
/// the cursor 1:1 horizontally but only 5/8 of dy vertically; above it, dy 1:1 and 1.5x dx horizontally. The cursor is
/// clamped to [0, $2D0] x [0, $16C], i.e. 720x364 (one past the last pixel, exactly as the ROM does it).
/// </summary>
public static class LisaMouse
{
    public const int MaxX = 0x2D0;
    public const int MaxY = 0x16C;
    public const int MaxStep = 127;
    /// <summary>Packet start byte: the ROM reads two more bytes when the dispatch byte is zero.</summary>
    public const byte PacketStart = 0x00;
    /// <summary>
    /// The pointer is armed: with $02A2 bit 4 set the dispatcher runs the region hit test after every packet ($FE2C6C ->
    /// $FE2C82), which is what makes the on-screen button under the cursor light up.
    /// </summary>
    public const byte Present = 0x86;
    /// <summary>
    /// The button event, measured on the boot ROM: $02A2 bit 4 is cleared, and when the pointer stands on one of the panel
    /// regions the ROM's hit loop ($FE2D0C) answers by returning that region's own id to its panel loop ($FE262A), which
    /// then takes the region's action. Outside a region the byte only clears bit 4 and nothing happens.
    /// </summary>
    public const byte Click = 0x06;

    /// <summary>The cursor movement one packet produces, as the ROM computes it.</summary>
    public static (int X, int Y) Step(int deltaX, int deltaY, int threshold)
    {
        int dx = Math.Clamp(deltaX, -MaxStep, MaxStep);
        int dy = Math.Clamp(deltaY, -MaxStep, MaxStep);
        if (Math.Abs(dx) + Math.Abs(dy) > threshold)
            return (((3 * dx) + (dx >= 0 ? 1 : 0)) >> 1, dy); // fast: 1.5x horizontally, 1:1 vertically
        int scaled = (5 * dy) + 2;
        if (scaled >= 0) scaled += 3;
        return (dx, scaled >> 3); // slow: 1:1 horizontally, 5/8 vertically
    }

    /// <summary>
    /// The packet a host relative move turns into. A host pixel is a screen pixel here, so the ROM's own scaling has to be
    /// undone: dy is kept and the horizontal byte is searched around the analytic guess, because the ROM's shifts truncate.
    /// </summary>
    public static (int DeltaX, int DeltaY) DeltasFor(int pixelX, int pixelY, int threshold)
    {
        if (pixelX == 0 && pixelY == 0) return (0, 0);
        if (Math.Abs(pixelX) + Math.Abs(pixelY) > threshold)
        {
            int guess = Math.Clamp((int)Math.Round(pixelX * 2.0 / 3.0, MidpointRounding.AwayFromZero), -MaxStep, MaxStep);
            int bestDelta = guess, bestError = int.MaxValue;
            for (int delta = Math.Max(-MaxStep, guess - 3); delta <= Math.Min(MaxStep, guess + 3); delta++)
            {
                if (Math.Abs(delta) + Math.Abs(pixelY) <= threshold) continue;
                int error = Math.Abs(Step(delta, pixelY, threshold).X - pixelX);
                if (error >= bestError) continue;
                bestError = error;
                bestDelta = delta;
            }
            return (bestDelta, Math.Clamp(pixelY, -MaxStep, MaxStep));
        }

        int slowY = Math.Clamp((int)Math.Round(pixelY * 8.0 / 5.0, MidpointRounding.AwayFromZero), -MaxStep, MaxStep);
        return (Math.Clamp(pixelX, -MaxStep, MaxStep), slowY);
    }
}
