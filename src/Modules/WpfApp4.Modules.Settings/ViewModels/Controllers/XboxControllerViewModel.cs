using WpfApp4.Services;

namespace WpfApp4.ViewModels.Controllers;

/// <summary>
/// Default Xbox Wireless / Series X|S / One / 360 controller profile with dedicated visual tester.
/// </summary>
public sealed class XboxControllerViewModel : ControllerProfileViewModelBase
{
    public const string Id = "xbox";

    public XboxControllerViewModel(
        ILocalizationService localizationService,
        IGamepadInputService gamepadService)
        : base(localizationService, gamepadService)
    {
    }

    public override string ProfileId => Id;

    public override string DisplayName => "Xbox Controller (Series X|S / One / 360)";

    public override string Subtitle => "XInput • Dual Analog • LT/RT Triggers • Rumble Motors";
}
