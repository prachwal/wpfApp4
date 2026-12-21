using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Services;

namespace WpfApp4.Modules.CreatiVision.ViewModels;

public sealed partial class CreatiVisionViewModel
{
    private readonly ExpansionSet<CreatiVisionViewModel> _expansions;
    public IReadOnlyList<EmulatorExpansion> Expansions => _expansions.Expansions;
    public IReadOnlyList<string> CopyExpansionIds => _expansions.CopyExpansionIds;
    public bool IoAttached => _session.IoAttached;
    public bool SetExpansionAttached(string id, bool attached) => _expansions.SetAttached(id, attached);
    public bool SetIoAttached(bool attached)
    {
        bool result = _session.SetIoAttached(attached);
        OnPropertyChanged(nameof(IoAttached));
        OnPropertyChanged(nameof(UserPort));
        OnPropertyChanged(nameof(UserPortOutputText));
        OnPropertyChanged(nameof(UserPortInputText));
        return result;
    }

    public EmulatorUserPortState? UserPort => _session.UserPort;
    public string UserPortInputText => UserPort is { } port ? $"{port.Input:X2}" : "";
    public string UserPortOutputText => UserPort is { } port ? $"{port.Output:X2} / {port.OutputMask:X2}" : "";
    public bool SetUserPortInput(byte value)
    {
        bool result = _session.SetUserPortInput(value);
        OnPropertyChanged(nameof(UserPort));
        OnPropertyChanged(nameof(UserPortInputText));
        return result;
    }
    public bool StrobeUserPort() => false;

    protected override void OnMachineTick()
    {
        base.OnMachineTick();
        OnPropertyChanged(nameof(IoAttached));
        OnPropertyChanged(nameof(UserPort));
        OnPropertyChanged(nameof(UserPortOutputText));
        OnPropertyChanged(nameof(UserPortInputText));
    }

    [RelayCommand]
    private void ToggleIo() => _ = SetExpansionAttached("io-interface", !IoAttached);

    [RelayCommand]
    private void ApplyIoInput(string? text)
    {
        if (byte.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte value))
            _ = SetUserPortInput(value);
    }
}
