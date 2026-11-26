using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace WpfApp4.Controls;

public partial class SearchBox : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(SearchBox),
        new FrameworkPropertyMetadata(
            string.Empty,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            null,
            null,
            isAnimationProhibited: false,
            UpdateSourceTrigger.PropertyChanged));

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder),
        typeof(string),
        typeof(SearchBox),
        new PropertyMetadata(null));

    public static readonly DependencyProperty ClearButtonLabelProperty = DependencyProperty.Register(
        nameof(ClearButtonLabel),
        typeof(string),
        typeof(SearchBox),
        new PropertyMetadata(null));

    public SearchBox()
    {
        InitializeComponent();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? Placeholder
    {
        get => (string?)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public string? ClearButtonLabel
    {
        get => (string?)GetValue(ClearButtonLabelProperty);
        set => SetValue(ClearButtonLabelProperty, value);
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        SetCurrentValue(TextProperty, string.Empty);
        SearchTextBox.Focus();
    }

    private void OnSearchTextBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !string.IsNullOrEmpty(Text))
        {
            SetCurrentValue(TextProperty, string.Empty);
            e.Handled = true;
        }
    }
}
