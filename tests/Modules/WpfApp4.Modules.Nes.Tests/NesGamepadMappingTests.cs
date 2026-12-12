using WpfApp4.Configuration;
using WpfApp4.Modules.Nes;
using WpfApp4.Modules.Nes.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Nes.Tests;

public sealed class NesGamepadMappingTests
{
    [Fact]
    public void UsesDefaultNesBindingsWhenNoNesMappingIsSaved()
    {
        UserSettings settings = new();
        GamepadState state = Connected(GamepadButtons.DPadDown | GamepadButtons.A | GamepadButtons.Back);

        Assert.Equal(NesButton.Down | NesButton.A | NesButton.Select, NesViewModel.MapGamepad(settings, state));
    }

    [Fact]
    public void UsesSavedNesBindingsForMenuAndButtons()
    {
        UserSettings settings = new()
        {
            ControllerTargetMappings = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
            {
                ["nes"] = new(StringComparer.Ordinal)
                {
                    ["Down"] = "LStickDown",
                    ["Start"] = "X",
                    ["A"] = "RB"
                }
            }
        };
        GamepadState state = Connected(GamepadButtons.X | GamepadButtons.RightShoulder, leftThumbY: -0.75);

        Assert.Equal(NesButton.Down | NesButton.Start | NesButton.A, NesViewModel.MapGamepad(settings, state));
    }

    private static GamepadState Connected(GamepadButtons buttons, double leftThumbY = 0) =>
        new(true, 0, buttons, 0, 0, 0, leftThumbY, 0, 0);
}
