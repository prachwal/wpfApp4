using System.Reflection;
using System.Windows.Media;

namespace WpfApp4.Modules.RasterDisplay.Rendering;

/// <summary>
/// What the shader renderer can use on this machine: the compiled shaders embedded at build time, and the pixel shader
/// versions the graphics adapter runs. Probed once; the result does not change while the app runs.
/// </summary>
internal static class RasterShaderProbe
{
    public const string SharpScaleResource = "WpfApp4.Modules.RasterDisplay.Shaders.SharpScale.ps";
    public const string CrtResource = "WpfApp4.Modules.RasterDisplay.Shaders.Crt.ps";

    private static readonly Lazy<RasterShaderCapabilities> Cached = new(Probe);

    public static RasterShaderCapabilities Current => Cached.Value;

    private static RasterShaderCapabilities Probe()
    {
        Assembly assembly = typeof(RasterShaderProbe).Assembly;
        return new RasterShaderCapabilities(
            SharpScaleBuilt: assembly.GetManifestResourceInfo(SharpScaleResource) is not null,
            CrtBuilt: assembly.GetManifestResourceInfo(CrtResource) is not null,
            PixelShader2: RenderCapability.IsPixelShaderVersionSupported(2, 0),
            PixelShader3: RenderCapability.IsPixelShaderVersionSupported(3, 0));
    }
}
