using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Emu.ChipDemos;

namespace WpfApp4.Modules.ChipDemos.ViewModels;

/// <summary>One parameter of the selected demo. A user edit goes to the demo; a value read from the demo is only reflected.</summary>
public sealed partial class DemoParameterViewModel : ObservableObject
{
    private readonly ChipDemo _demo;
    private bool _reflecting;

    public DemoParameterViewModel(ChipDemo demo, DemoParameter parameter)
    {
        ArgumentNullException.ThrowIfNull(demo);
        ArgumentNullException.ThrowIfNull(parameter);
        _demo = demo;
        Parameter = parameter;
    }

    /// <summary>Raised after a user edit has reached the demo.</summary>
    public event EventHandler? ValueApplied;

    public DemoParameter Parameter { get; }

    [ObservableProperty]
    private double _value;

    /// <summary>The last range error (the value goes back to the demo's one).</summary>
    [ObservableProperty]
    private string? _error;

    public bool IsNumber => Parameter.Kind == DemoParameterKind.Number;

    public bool IsChoice => Parameter.Kind == DemoParameterKind.Choice;

    public bool IsToggle => Parameter.Kind == DemoParameterKind.Toggle;

    public bool IsAction => Parameter.Kind == DemoParameterKind.Action;

    public bool IsChecked
    {
        get => Value != 0;
        set => Value = value ? 1 : 0;
    }

    /// <summary>Shows a value read from the demo without sending it back.</summary>
    public void Reflect(double value)
    {
        _reflecting = true;
        try
        {
            Value = value;
        }
        finally
        {
            _reflecting = false;
        }
    }

    partial void OnValueChanged(double value)
    {
        OnPropertyChanged(nameof(IsChecked));
        if (_reflecting || Parameter.Kind == DemoParameterKind.Action)
        {
            return;
        }

        try
        {
            _demo.SetParameter(Parameter.Key, value);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            Error = ex.Message;
            Reflect(_demo.Values[Parameter.Key]);
            return;
        }

        Error = null;
        ValueApplied?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Invoke()
    {
        _demo.SetParameter(Parameter.Key, 1);
        ValueApplied?.Invoke(this, EventArgs.Empty);
    }
}
