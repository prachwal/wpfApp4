using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace WpfApp4.Controls;

/// <summary>
/// WPF pixel shader (<c>Crt.fx</c>, <c>ps_3_0</c>) for CRT curvature, bloom/glow, and glass vignette inside <see cref="PixelPerfectViewport"/>.
/// </summary>
internal sealed class CrtShaderEffect : ShaderEffect
{
    private const string ResourceName = "WpfApp4.Shaders.Crt.ps";

    private static readonly Lazy<bool> Available = new(ProbeAvailability);

    public static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty(nameof(Input), typeof(CrtShaderEffect), 0, SamplingMode.Bilinear);

    public static readonly DependencyProperty DestProperty = RegisterConstant(nameof(Dest), 0);
    public static readonly DependencyProperty TextureProperty = RegisterConstant(nameof(Texture), 1);
    public static readonly DependencyProperty ScanlinesProperty = RegisterConstant(nameof(Scanlines), 2);
    public static readonly DependencyProperty LookProperty = RegisterConstant(nameof(Look), 3);

    public CrtShaderEffect()
    {
        using Stream stream = typeof(CrtShaderEffect).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded shader '{ResourceName}' is missing.");
        PixelShader shader = new();
        shader.SetStreamSource(stream);
        PixelShader = shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(DestProperty);
        UpdateShaderValue(TextureProperty);
        UpdateShaderValue(ScanlinesProperty);
        UpdateShaderValue(LookProperty);
    }

    public static bool IsAvailable => Available.Value;

    public Brush Input
    {
        get => (Brush)GetValue(InputProperty);
        set => SetValue(InputProperty, value);
    }

    public Point4D Dest
    {
        get => (Point4D)GetValue(DestProperty);
        set => SetValue(DestProperty, value);
    }

    public Point4D Texture
    {
        get => (Point4D)GetValue(TextureProperty);
        set => SetValue(TextureProperty, value);
    }

    public Point4D Scanlines
    {
        get => (Point4D)GetValue(ScanlinesProperty);
        set => SetValue(ScanlinesProperty, value);
    }

    public Point4D Look
    {
        get => (Point4D)GetValue(LookProperty);
        set => SetValue(LookProperty, value);
    }

    private static DependencyProperty RegisterConstant(string name, int register) =>
        DependencyProperty.Register(
            name,
            typeof(Point4D),
            typeof(CrtShaderEffect),
            new PropertyMetadata(default(Point4D), PixelShaderConstantCallback(register)));

    private static bool ProbeAvailability() =>
        typeof(CrtShaderEffect).Assembly.GetManifestResourceInfo(ResourceName) is not null
        && RenderCapability.IsPixelShaderVersionSupported(3, 0);
}
