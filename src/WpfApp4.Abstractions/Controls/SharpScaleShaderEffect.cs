using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace WpfApp4.Controls;

/// <summary>
/// WPF pixel shader (<c>SharpScale.fx</c>, <c>ps_2_0</c>) for sharp bilinear scaling inside <see cref="PixelPerfectViewport"/>.
/// </summary>
internal sealed class SharpScaleShaderEffect : ShaderEffect
{
    private const string ResourceName = "WpfApp4.Shaders.SharpScale.ps";

    private static readonly Lazy<bool> Available = new(ProbeAvailability);

    public static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty(nameof(Input), typeof(SharpScaleShaderEffect), 0, SamplingMode.Bilinear);

    public static readonly DependencyProperty DestProperty = RegisterConstant(nameof(Dest), 0);
    public static readonly DependencyProperty TextureProperty = RegisterConstant(nameof(Texture), 1);
    public static readonly DependencyProperty ScanlinesProperty = RegisterConstant(nameof(Scanlines), 2);

    public SharpScaleShaderEffect()
    {
        using Stream stream = typeof(SharpScaleShaderEffect).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded shader '{ResourceName}' is missing.");
        PixelShader shader = new();
        shader.SetStreamSource(stream);
        PixelShader = shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(DestProperty);
        UpdateShaderValue(TextureProperty);
        UpdateShaderValue(ScanlinesProperty);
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

    private static DependencyProperty RegisterConstant(string name, int register) =>
        DependencyProperty.Register(
            name,
            typeof(Point4D),
            typeof(SharpScaleShaderEffect),
            new PropertyMetadata(default(Point4D), PixelShaderConstantCallback(register)));

    private static bool ProbeAvailability() =>
        typeof(SharpScaleShaderEffect).Assembly.GetManifestResourceInfo(ResourceName) is not null
        && RenderCapability.IsPixelShaderVersionSupported(2, 0);
}
