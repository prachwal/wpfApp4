namespace WpfApp4.Configuration;

public sealed record WindowPlacementSettings
{
    public const double MinWidth = 400;

    public const double MinHeight = 300;

    public const double DefaultWidth = 1040;

    public const double DefaultHeight = 680;

    public double Width { get; init; } = DefaultWidth;

    public double Height { get; init; } = DefaultHeight;

    public double Left { get; init; }

    public double Top { get; init; }

    public bool IsMaximized { get; init; }
}
