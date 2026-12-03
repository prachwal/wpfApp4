namespace WpfApp4.RasterDisplay;

/// <summary>
/// Which code draws the raster display. <see cref="Managed"/> is the CPU path (default); <see cref="Shader"/> runs the
/// sharp-bilinear and CRT looks as WPF pixel shaders on the GPU, and falls back to managed when it cannot.
/// </summary>
public enum RasterRendererMode
{
    Managed = 0,
    Shader = 1
}
