namespace WpfApp4.Modules;

/// <summary>One decorative element under or beside the badge caption: a bar, a block or a key.</summary>
public sealed record BadgeAccent(
    string Color,
    double X = 4,
    double Width = 22,
    double Top = 21,
    double Height = 2.5,
    double Radius = 0);

/// <summary>
/// Everything the application needs to present a machine, owned by the machine's module:
/// navigation data (id, label key, order, glyph) and the Home badge (caption, colours,
/// accent bars) or a pack URI string to the module's own badge XAML for hand-drawn marks.
/// </summary>
public sealed record MachinePresentation(
    string Id,
    string NavigationLabelKey,
    int Order,
    string Glyph,
    string BadgeCaption,
    string BadgeBackground,
    string BadgeForeground = "#FFFFFF",
    double BadgeCaptionSize = 14,
    IReadOnlyList<BadgeAccent>? Accents = null,
    string? BadgeOverride = null)
{
    /// <summary>Accent elements of the badge; empty when the badge is fully hand-drawn.</summary>
    public IReadOnlyList<BadgeAccent> Accents { get; init; } = Accents ?? [];
}
