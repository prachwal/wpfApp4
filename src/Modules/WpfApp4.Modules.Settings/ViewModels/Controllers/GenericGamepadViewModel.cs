using WpfApp4.Services;

namespace WpfApp4.ViewModels.Controllers;

/// <summary>
/// Generic XInput / Retro USB Gamepad profile with compact diagnostic view.
/// </summary>
public sealed class GenericGamepadViewModel : ControllerProfileViewModelBase
{
    public const string Id = "generic";

    public GenericGamepadViewModel(
        ILocalizationService localizationService,
        IGamepadInputService gamepadService)
        : base(localizationService, gamepadService)
    {
    }

    public override string ProfileId => Id;

    public override string DisplayName => "Generic XInput / Retro Gamepad";

    public override string Subtitle => "Standard 14-button + 4-axis + 2-trigger XInput layout";

    protected override string ResolveDefaultBinding(TargetControlDefinition control) =>
        control.DefaultBinding switch
        {
            "DPadUp" => "LStickUp",
            "DPadDown" => "LStickDown",
            "DPadLeft" => "LStickLeft",
            "DPadRight" => "LStickRight",
            _ => control.DefaultBinding
        };
}
