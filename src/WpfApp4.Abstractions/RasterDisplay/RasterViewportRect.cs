namespace WpfApp4.RasterDisplay;

/// <summary>
/// Computed target viewport rectangle and effective scale factors in device-independent units.
/// </summary>
public readonly record struct RasterViewportRect(
    double X,
    double Y,
    double Width,
    double Height,
    double ScaleX,
    double ScaleY);
