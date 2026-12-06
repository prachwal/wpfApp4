using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfApp4.ViewModels;

public sealed partial class AudioOption<T> : ObservableObject
{
    public AudioOption(T value, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);

        Value = value;
        Label = label;
    }

    public T Value { get; }

    [ObservableProperty]
    public partial string Label { get; set; }
}
