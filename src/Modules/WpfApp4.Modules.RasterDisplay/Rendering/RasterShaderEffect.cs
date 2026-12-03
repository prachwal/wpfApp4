using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace WpfApp4.Modules.RasterDisplay.Rendering;

/// <summary>
/// WPF pixel shader for the raster frame (SharpScale.fx or Crt.fx, compiled by the csproj). The frame is the sampler
/// <see cref="Input"/>; the constants place the picture inside the element and set the sharp-bilinear and CRT values.
/// The shaders address the sampler in picture UV through <see cref="Dest"/>, so <see cref="Input"/> must cover the picture.
/// </summary>
internal sealed class RasterShaderEffect : ShaderEffect
{
    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty(nameof(Input), typeof(RasterShaderEffect), 0);
    public static readonly DependencyProperty DestProperty = RegisterConstant(nameof(Dest), 0);
    public static readonly DependencyProperty TextureProperty = RegisterConstant(nameof(Texture), 1);
    public static readonly DependencyProperty ScanlinesProperty = RegisterConstant(nameof(Scanlines), 2);
    public static readonly DependencyProperty LookProperty = RegisterConstant(nameof(Look), 3);

    public RasterShaderEffect(string resourceName)
    {
        using Stream stream = typeof(RasterShaderEffect).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded shader '{resourceName}' is missing.");
        PixelShader shader = new();
        shader.SetStreamSource(stream);
        PixelShader = shader;
    }

    /// <summary>The raster frame, drawn over the picture rectangle (<see cref="Dest"/>).</summary>
    public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }

    /// <summary>Picture rectangle inside the element, in element UV (x, y, width, height).</summary>
    public Point4D Dest { get => (Point4D)GetValue(DestProperty); set => SetValue(DestProperty, value); }

    /// <summary>Frame width and height in texels, and display pixels per texel (x, y).</summary>
    public Point4D Texture { get => (Point4D)GetValue(TextureProperty); set => SetValue(TextureProperty, value); }

    /// <summary>Scanline strength, scanline period in texels, glow, glass (CRT only glow and glass stay 0).</summary>
    public Point4D Scanlines { get => (Point4D)GetValue(ScanlinesProperty); set => SetValue(ScanlinesProperty, value); }

    /// <summary>Curvature, brightness, colour bleed (0..1), saturation (1 = neutral). Used by the CRT shader only.</summary>
    public Point4D Look { get => (Point4D)GetValue(LookProperty); set => SetValue(LookProperty, value); }

    private static DependencyProperty RegisterConstant(string name, int register) =>
        DependencyProperty.Register(
            name,
            typeof(Point4D),
            typeof(RasterShaderEffect),
            new PropertyMetadata(default(Point4D), PixelShaderConstantCallback(register)));
}
