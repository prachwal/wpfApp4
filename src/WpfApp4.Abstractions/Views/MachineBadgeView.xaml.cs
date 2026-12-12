using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfApp4.Modules;

namespace WpfApp4.Views;

/// <summary>
/// Draws a machine badge from its <see cref="MachinePresentation"/>: a rounded 32x32 tile with
/// the caption and the accent bars, or the visual from <see cref="MachinePresentation.BadgeOverride"/>
/// for hand-drawn marks. Sized by the host through a Viewbox-like container.
/// </summary>
public partial class MachineBadgeView : UserControl
{
    public static readonly DependencyProperty PresentationProperty = DependencyProperty.Register(
        nameof(Presentation),
        typeof(MachinePresentation),
        typeof(MachineBadgeView),
        new PropertyMetadata(null, (d, _) => ((MachineBadgeView)d).Render()));

    public MachineBadgeView()
    {
        InitializeComponent();
    }

    public MachinePresentation? Presentation
    {
        get => (MachinePresentation?)GetValue(PresentationProperty);
        set => SetValue(PresentationProperty, value);
    }

    private void Render()
    {
        MachinePresentation? presentation = Presentation;
        if (presentation is null)
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        Visibility = Visibility.Visible;
        if (presentation.BadgeOverride is { } badgeOverride)
        {
            // The pack scheme is registered in any WPF application; tests construct modules without rendering badges.
            // LoadComponent takes a relative pack URI, so "pack://application:,,,/Asm;component/X.xaml" becomes "/Asm;component/X.xaml".
            _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
            const string prefix = "pack://application:,,,/";
            string relativePath = badgeOverride.StartsWith(prefix, StringComparison.Ordinal)
                ? "/" + badgeOverride[prefix.Length..]
                : badgeOverride;
            Root.Child = (UIElement)Application.LoadComponent(new Uri(relativePath, UriKind.Relative));
            return;
        }

        Root.Background = ParseColor(presentation.BadgeBackground);
        Canvas canvas = new() { Width = 30, Height = 30 };
        TextBlock caption = new()
        {
            Text = presentation.BadgeCaption,
            FontFamily = new FontFamily("Bahnschrift, Segoe UI"),
            FontWeight = FontWeights.Bold,
            FontSize = presentation.BadgeCaptionSize,
            Foreground = ParseColor(presentation.BadgeForeground),
            TextAlignment = TextAlignment.Center,
            Width = 30,
        };
        Canvas.SetTop(caption, 3);
        canvas.Children.Add(caption);
        foreach (BadgeAccent accent in presentation.Accents)
        {
            Rectangle shape = new()
            {
                Fill = ParseColor(accent.Color),
                Width = accent.Width,
                Height = accent.Height,
                RadiusX = accent.Radius,
                RadiusY = accent.Radius,
            };
            Canvas.SetLeft(shape, accent.X);
            Canvas.SetTop(shape, accent.Top);
            canvas.Children.Add(shape);
        }

        Root.Child = canvas;
    }

    private static SolidColorBrush ParseColor(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
