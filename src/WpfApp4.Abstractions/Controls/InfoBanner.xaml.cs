using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfApp4.Controls;

public enum InfoBannerSeverity
{
    Info,
    Success,
    Warning,
    Error
}

public partial class InfoBanner : UserControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(InfoBanner),
        new PropertyMetadata(null));

    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message),
        typeof(string),
        typeof(InfoBanner),
        new PropertyMetadata(null));

    public static readonly DependencyProperty SeverityProperty = DependencyProperty.Register(
        nameof(Severity),
        typeof(InfoBannerSeverity),
        typeof(InfoBanner),
        new PropertyMetadata(InfoBannerSeverity.Info));

    public static readonly DependencyProperty IsClosableProperty = DependencyProperty.Register(
        nameof(IsClosable),
        typeof(bool),
        typeof(InfoBanner),
        new PropertyMetadata(false));

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen),
        typeof(bool),
        typeof(InfoBanner),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty ActionContentProperty = DependencyProperty.Register(
        nameof(ActionContent),
        typeof(object),
        typeof(InfoBanner),
        new PropertyMetadata(null));

    public static readonly DependencyProperty ActionCommandProperty = DependencyProperty.Register(
        nameof(ActionCommand),
        typeof(ICommand),
        typeof(InfoBanner),
        new PropertyMetadata(null));

    public static readonly DependencyProperty ActionCommandParameterProperty = DependencyProperty.Register(
        nameof(ActionCommandParameter),
        typeof(object),
        typeof(InfoBanner),
        new PropertyMetadata(null));

    public static readonly DependencyProperty CloseCommandProperty = DependencyProperty.Register(
        nameof(CloseCommand),
        typeof(ICommand),
        typeof(InfoBanner),
        new PropertyMetadata(null));

    public static readonly DependencyProperty CloseCommandParameterProperty = DependencyProperty.Register(
        nameof(CloseCommandParameter),
        typeof(object),
        typeof(InfoBanner),
        new PropertyMetadata(null));

    public static readonly DependencyProperty CloseButtonLabelProperty = DependencyProperty.Register(
        nameof(CloseButtonLabel),
        typeof(string),
        typeof(InfoBanner),
        new PropertyMetadata(null));

    public static readonly DependencyProperty MessageAutomationIdProperty = DependencyProperty.Register(
        nameof(MessageAutomationId),
        typeof(string),
        typeof(InfoBanner),
        new PropertyMetadata(null));

    public static readonly DependencyProperty ExtraContentProperty = DependencyProperty.Register(
        nameof(ExtraContent),
        typeof(object),
        typeof(InfoBanner),
        new PropertyMetadata(null));

    public InfoBanner()
    {
        InitializeComponent();
    }

    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Message
    {
        get => (string?)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public InfoBannerSeverity Severity
    {
        get => (InfoBannerSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public bool IsClosable
    {
        get => (bool)GetValue(IsClosableProperty);
        set => SetValue(IsClosableProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public object? ActionContent
    {
        get => GetValue(ActionContentProperty);
        set => SetValue(ActionContentProperty, value);
    }

    public ICommand? ActionCommand
    {
        get => (ICommand?)GetValue(ActionCommandProperty);
        set => SetValue(ActionCommandProperty, value);
    }

    public object? ActionCommandParameter
    {
        get => GetValue(ActionCommandParameterProperty);
        set => SetValue(ActionCommandParameterProperty, value);
    }

    public ICommand? CloseCommand
    {
        get => (ICommand?)GetValue(CloseCommandProperty);
        set => SetValue(CloseCommandProperty, value);
    }

    public string? CloseButtonLabel
    {
        get => (string?)GetValue(CloseButtonLabelProperty);
        set => SetValue(CloseButtonLabelProperty, value);
    }

    public string? MessageAutomationId
    {
        get => (string?)GetValue(MessageAutomationIdProperty);
        set => SetValue(MessageAutomationIdProperty, value);
    }

    public object? ExtraContent
    {
        get => GetValue(ExtraContentProperty);
        set => SetValue(ExtraContentProperty, value);
    }

    public object? CloseCommandParameter
    {
        get => GetValue(CloseCommandParameterProperty);
        set => SetValue(CloseCommandParameterProperty, value);
    }
}
