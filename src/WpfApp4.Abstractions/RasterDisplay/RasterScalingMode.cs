namespace WpfApp4.RasterDisplay;

/// <summary>
/// Scaling strategy used to map the raster framebuffer into the display viewport.
/// </summary>
public enum RasterScalingMode
{
    /// <summary>
    /// Scales uniformly to fit the viewport while preserving exact pixel aspect ratio (letterbox/pillarbox).
    /// </summary>
    Fit = 0,

    /// <summary>
    /// Scales by the largest whole integer multiple that fits inside the viewport (falls back to Fit below 1x).
    /// </summary>
    IntegerScale = 1,

    /// <summary>
    /// Stretches to fill the entire viewport, ignoring aspect ratio.
    /// </summary>
    Stretch = 2
}
