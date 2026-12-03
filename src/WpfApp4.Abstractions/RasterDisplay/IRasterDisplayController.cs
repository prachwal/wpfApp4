namespace WpfApp4.RasterDisplay;

/// <summary>
/// Remote control of the raster display demo source (MCP <c>raster_display</c>). Setters take effect on the UI thread
/// through the implementation; reads return the current values.
/// </summary>
public interface IRasterDisplayController
{
    bool IsRunning { get; }

    RasterTestPattern Pattern { get; set; }

    RasterRefreshMode RefreshMode { get; set; }

    /// <summary>Frames per second for <see cref="RasterRefreshMode.Paced"/>, 1 to <see cref="MaxFrameRateLimit"/>.</summary>
    int FrameRateLimit { get; set; }

    /// <summary>Frames of delay for <see cref="RasterTestPattern.DelayedScene"/>, 1 to <see cref="MaxDelayFrames"/>.</summary>
    int DelayFrames { get; set; }

    RasterFilterMode FilterMode { get; set; }

    /// <summary>CRT look strength, 0 to <see cref="RasterDisplayConfig.MaxCrtStrength"/>.</summary>
    int CrtStrength { get; set; }

    /// <summary>Requested renderer (managed or shader).</summary>
    RasterRendererMode Renderer { get; set; }

    /// <summary>The renderer that draws now, after fallbacks.</summary>
    RasterRendererMode ActiveRenderer { get; }

    /// <summary>Why <see cref="ActiveRenderer"/> is used.</summary>
    RasterRendererReason RendererReason { get; }

    void Play();

    void Halt();

    public const int MaxFrameRateLimit = 1000;

    public const int MaxDelayFrames = 60;
}
