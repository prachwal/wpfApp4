namespace WpfApp4.RasterDisplay;

/// <summary>
/// How the producer loop of a test-pattern source is paced.
/// </summary>
public enum RasterRefreshMode
{
    /// <summary>Paced to <c>FrameRateLimit</c> frames per second (default 60).</summary>
    Paced = 0,

    /// <summary>No pacing: the loop runs as fast as the processor allows (same as the benchmark switch).</summary>
    Unlimited = 1
}
