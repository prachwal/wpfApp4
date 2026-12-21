using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Services;

namespace WpfApp4.Modules.Einstein.ViewModels;

public sealed partial class EinsteinViewModel : IEmulatorUserPortController
{
    public EmulatorUserPortState? UserPort => _session.UserPort;
    public bool IsUserPortAvailable => UserPort is not null;
    public bool UserPortReady => UserPort?.Ready == true;
    public string UserPortInputText => UserPort is { } port ? $"{port.Input:X2}" : "";
    public string UserPortOutputText => UserPort is { } port ? $"{port.Output:X2} / {port.OutputMask:X2}" : "";

    public bool SetUserPortInput(byte value) => _session.SetUserPortInput(value);
    public bool StrobeUserPort() => _session.StrobeUserPort();

    private static bool CanSetUserPortInput(string? text) =>
        byte.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);

    [RelayCommand(CanExecute = nameof(CanSetUserPortInput))]
    private void ApplyUserPortInput(string? text)
    {
        if (byte.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte value))
            _ = SetUserPortInput(value);
    }

    [RelayCommand]
    private void PulseUserPort() => _ = StrobeUserPort();
}
