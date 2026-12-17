using WpfApp4.Modules.CosmacVip.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.CosmacVip;

public sealed class CosmacVipModule : MachineModuleBase
{
    public const string ModuleId = "cosmacvip";

    public CosmacVipModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_CosmacVip",
                Order: 74,
                Glyph: "\uEEA1",
                BadgeCaption: "VIP",
                BadgeBackground: "#2C3E50",
                BadgeForeground: "#ECF0F1"),
            typeof(CosmacVipEmulatorSession), typeof(CosmacVipViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController))
    {
    }

    public override string Name => "COSMAC VIP";
}
