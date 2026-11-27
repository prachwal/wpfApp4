namespace WpfApp4.RasterDisplay;

/// <summary>
/// CRT monitor phosphor output mode applied globally to the raster display framebuffer.
/// </summary>
public enum RasterMonitorMode
{
    /// <summary>Full RGB color output (no monochrome phosphor conversion).</summary>
    Color = 0,

    /// <summary>Monochrome P3 Amber CRT phosphor.</summary>
    MonochromeAmber = 1,

    /// <summary>Monochrome P1/P31 Green CRT phosphor.</summary>
    MonochromeGreen = 2,

    /// <summary>Monochrome P4 Black &amp; White CRT phosphor.</summary>
    MonochromeWhite = 3
}
