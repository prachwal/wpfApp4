namespace WpfApp4.RasterDisplay;

/// <summary>
/// Live presentation and throughput telemetry snapshot for the raster display surface.
/// </summary>
public readonly record struct RasterDisplayMetrics(
    double PresentedFps,
    double SubmittedFps,
    double FrameTimeMs,
    double BlitTimeUs,
    long SubmittedFrames,
    long PresentedFrames,
    long DroppedFrames);
