using Embersail.Core;

namespace Embersail.Cdp1802;

/// <summary>Translates the CLEAR and WAIT pin levels into a hardware mode.</summary>
public static class CpuModeResolver
{
    /// <summary>Resolves the hardware mode from the supplied pin levels.</summary>
    /// <param name="pins">The external pin levels.</param>
    /// <returns>The hardware mode selected by CLEAR and WAIT.</returns>
    public static CpuMode Resolve(LinePins pins)
    {
        ArgumentNullException.ThrowIfNull(pins);
        return Resolve(pins.ClearHigh, pins.WaitHigh);
    }

    /// <summary>Determines whether a mode executes instructions and arbitrates requests.</summary>
    /// <param name="mode">The resolved hardware mode.</param>
    /// <returns><see langword="true"/> for the RUN variants.</returns>
    public static bool IsRunMode(CpuMode mode) =>
        mode is CpuMode.Run or CpuMode.RunRomRam or CpuMode.RunRamOnly;

    /// <summary>Resolves the hardware mode from the CLEAR and WAIT levels.</summary>
    /// <param name="clearHigh">Whether CLEAR is at the high level.</param>
    /// <param name="waitHigh">Whether WAIT is at the high level.</param>
    /// <returns>The hardware mode selected by CLEAR and WAIT.</returns>
    public static CpuMode Resolve(bool clearHigh, bool waitHigh) => (clearHigh, waitHigh) switch
    {
        (false, false) => CpuMode.Load,
        (false, true) => CpuMode.Reset,
        (true, false) => CpuMode.Pause,
        (true, true) => CpuMode.Run,
    };
}
