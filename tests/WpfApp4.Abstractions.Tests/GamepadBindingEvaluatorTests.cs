using System.Text.Json;
using WpfApp4.Configuration;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class GamepadBindingEvaluatorTests
{
    private sealed class FakeGamepadInputService : IGamepadInputService
    {
        public List<(int SlotIndex, double Deadzone)> Calls { get; } = [];

        public Dictionary<int, GamepadState> StatesBySlot { get; } = [];

        public GamepadState GetState(int slotIndex, double deadzone = 0.12)
        {
            Calls.Add((slotIndex, deadzone));
            return StatesBySlot.TryGetValue(slotIndex, out GamepadState state)
                ? state
                : new GamepadState(false, slotIndex, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        }

        public IReadOnlyList<int> GetConnectedSlots() => [.. StatesBySlot.Where(kv => kv.Value.IsConnected).Select(kv => kv.Key)];

        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
    }

    [Fact]
    public void ResolveAssignment_LegacyFallback_AssignsControllerSlotIndexToFallbackPortAndUnassignsOthers()
    {
        UserSettings settings = new()
        {
            ControllerSlotIndex = 2
        };

        GamepadPortAssignment port1 = GamepadBindingEvaluator.ResolveAssignment(settings, port: 1, fallbackPort: 2, machineKey: "c64");
        GamepadPortAssignment port2 = GamepadBindingEvaluator.ResolveAssignment(settings, port: 2, fallbackPort: 2, machineKey: "c64");

        Assert.Equal(new GamepadPortAssignment(1, -1), port1);
        Assert.Equal(new GamepadPortAssignment(2, 2), port2);
        Assert.Equal(-1, GamepadBindingEvaluator.ResolveSlotForPort(settings, port: 1, fallbackPort: 2, machineKey: "c64"));
        Assert.Equal(2, GamepadBindingEvaluator.ResolveSlotForPort(settings, port: 2, fallbackPort: 2, machineKey: "c64"));
    }

    [Fact]
    public void ResolveAssignment_GlobalMapping_OverridesLegacyFallbackAcrossMultiplePorts()
    {
        UserSettings settings = new()
        {
            ControllerSlotIndex = 3,
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                [GamepadBindingEvaluator.GlobalAssignmentKey] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1),
                    new GamepadPortAssignment(3, -1)
                ]
            }
        };

        Assert.Equal(0, GamepadBindingEvaluator.ResolveSlotForPort(settings, port: 1, fallbackPort: 1));
        Assert.Equal(1, GamepadBindingEvaluator.ResolveSlotForPort(settings, port: 2, fallbackPort: 1));
        Assert.Equal(-1, GamepadBindingEvaluator.ResolveSlotForPort(settings, port: 3, fallbackPort: 1));
        Assert.Equal(-1, GamepadBindingEvaluator.ResolveSlotForPort(settings, port: 4, fallbackPort: 1));
    }

    [Fact]
    public void ResolveAssignment_MachineOverride_TakesPrecedenceOverGlobalAndCaseInsensitive()
    {
        GamepadPortAssignment globalPort1 = new(1, 0, TargetProfileId: "joystick-1btn", DeadzonePercent: 10);
        GamepadPortAssignment globalPort2 = new(2, 1);
        GamepadPortAssignment c64Port1 = new(1, 2, TargetProfileId: "paddle", ControllerProfileId: "xbox", DeadzonePercent: 25);

        UserSettings settings = new()
        {
            ControllerSlotIndex = 3,
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                [GamepadBindingEvaluator.GlobalAssignmentKey] = [globalPort1, globalPort2],
                ["c64"] = [c64Port1]
            }
        };

        GamepadPortAssignment resolvedPort1 = GamepadBindingEvaluator.ResolveAssignment(settings, port: 1, fallbackPort: 2, machineKey: "C64");
        GamepadPortAssignment resolvedPort2 = GamepadBindingEvaluator.ResolveAssignment(settings, port: 2, fallbackPort: 2, machineKey: "C64");
        GamepadPortAssignment resolvedNesPort1 = GamepadBindingEvaluator.ResolveAssignment(settings, port: 1, fallbackPort: 1, machineKey: "nes");

        Assert.Equal(c64Port1, resolvedPort1);
        Assert.Equal(globalPort2, resolvedPort2);
        Assert.Equal(globalPort1, resolvedNesPort1);
    }

    [Fact]
    public void ResolveSlotForPort_ClampsOutOfRangePositiveSlot()
    {
        UserSettings settings = new()
        {
            ControllerSlotIndex = 99
        };

        Assert.Equal(IGamepadInputService.MaxSlots - 1, GamepadBindingEvaluator.ResolveSlotForPort(settings, port: 1, fallbackPort: 1));
    }

    [Fact]
    public void GetStateForPort_ReturnsDisconnectedForNullServiceOrUnassignedPort_AndUsesPerPortDeadzone()
    {
        FakeGamepadInputService fake = new();
        fake.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.A, 0, 0, 0.5, 0, 0, 0);
        fake.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.B, 0, 0, 0, -0.7, 0, 0);

        UserSettings settings = new()
        {
            ControllerDeadzonePercent = 15,
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["nes"] =
                [
                    new GamepadPortAssignment(1, 0, DeadzonePercent: 30),
                    new GamepadPortAssignment(2, 1, DeadzonePercent: 80),
                    new GamepadPortAssignment(3, -1, DeadzonePercent: 5)
                ]
            }
        };

        GamepadState nullServiceState = GamepadBindingEvaluator.GetStateForPort(null, settings, port: 1, fallbackPort: 1, machineKey: "nes");
        Assert.False(nullServiceState.IsConnected);

        GamepadState port1 = GamepadBindingEvaluator.GetStateForPort(fake, settings, port: 1, fallbackPort: 1, machineKey: "nes");
        GamepadState port2 = GamepadBindingEvaluator.GetStateForPort(fake, settings, port: 2, fallbackPort: 1, machineKey: "nes");
        GamepadState port3 = GamepadBindingEvaluator.GetStateForPort(fake, settings, port: 3, fallbackPort: 1, machineKey: "nes");

        Assert.True(port1.IsConnected);
        Assert.Equal(0, port1.SlotIndex);
        Assert.True(port2.IsConnected);
        Assert.Equal(1, port2.SlotIndex);
        Assert.False(port3.IsConnected);

        Assert.Collection(
            fake.Calls,
            call =>
            {
                Assert.Equal(0, call.SlotIndex);
                Assert.Equal(0.30, call.Deadzone, precision: 6);
            },
            call =>
            {
                Assert.Equal(1, call.SlotIndex);
                Assert.Equal(0.50, call.Deadzone, precision: 6);
            });
    }

    [Fact]
    public void GetStateForPort_UsesGlobalControllerDeadzonePercentWhenAssignmentDoesNotOverride()
    {
        FakeGamepadInputService fake = new();
        fake.StatesBySlot[2] = new GamepadState(true, 2, GamepadButtons.X, 0, 0, 0, 0, 0, 0);

        UserSettings settings = new()
        {
            ControllerSlotIndex = 2,
            ControllerDeadzonePercent = 20
        };

        GamepadState state = GamepadBindingEvaluator.GetStateForPort(fake, settings, port: 1, fallbackPort: 1);

        Assert.True(state.IsConnected);
        Assert.Single(fake.Calls);
        Assert.Equal(2, fake.Calls[0].SlotIndex);
        Assert.Equal(0.20, fake.Calls[0].Deadzone, precision: 6);
    }

    [Fact]
    public void ResolveMappings_PrefersAssignmentTargetProfile_ThenDefault_ThenLegacyControllerMappings()
    {
        Dictionary<string, string> paddleMap = new(StringComparer.Ordinal) { ["Fire"] = "RB" };
        Dictionary<string, string> joyMap = new(StringComparer.Ordinal) { ["Fire"] = "X" };
        Dictionary<string, string> legacyMap = new(StringComparer.Ordinal) { ["Fire"] = "Y" };

        UserSettings settings = new()
        {
            ControllerTargetProfileId = "nes-pad",
            ControllerMappings = legacyMap,
            ControllerTargetMappings = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
            {
                ["paddle"] = paddleMap,
                ["joystick-1btn"] = joyMap
            }
        };

        IReadOnlyDictionary<string, string>? resolvedOverride = GamepadBindingEvaluator.ResolveMappings(
            settings,
            new GamepadPortAssignment(1, 0, TargetProfileId: "paddle"),
            "joystick-1btn");
        Assert.Same(paddleMap, resolvedOverride);

        IReadOnlyDictionary<string, string>? resolvedDefault = GamepadBindingEvaluator.ResolveMappings(
            settings,
            new GamepadPortAssignment(1, 0),
            "joystick-1btn");
        Assert.Same(joyMap, resolvedDefault);

        IReadOnlyDictionary<string, string>? resolvedLegacy = GamepadBindingEvaluator.ResolveMappings(
            settings,
            new GamepadPortAssignment(1, 0),
            "nes-pad");
        Assert.Same(legacyMap, resolvedLegacy);

        IReadOnlyDictionary<string, string>? resolvedMissing = GamepadBindingEvaluator.ResolveMappings(
            settings,
            new GamepadPortAssignment(1, 0, TargetProfileId: "unknown"),
            "joystick-1btn");
        Assert.Null(resolvedMissing);
    }

    [Fact]
    public void ReadAxis_ReturnsExpectedAxisValuesAndZeroWhenDisconnectedOrUnknown()
    {
        GamepadState connected = new(true, 0, GamepadButtons.None, 0.25, 0.85, -0.4, 0.6, 0.3, -0.9);
        GamepadState disconnected = new(false, 0, GamepadButtons.None, 0.25, 0.85, -0.4, 0.6, 0.3, -0.9);

        Assert.Equal(-0.4, GamepadBindingEvaluator.ReadAxis("LStickX", connected));
        Assert.Equal(0.6, GamepadBindingEvaluator.ReadAxis("LStickY", connected));
        Assert.Equal(0.3, GamepadBindingEvaluator.ReadAxis("RStickX", connected));
        Assert.Equal(-0.9, GamepadBindingEvaluator.ReadAxis("RStickY", connected));
        Assert.Equal(0.25, GamepadBindingEvaluator.ReadAxis("LT", connected));
        Assert.Equal(0.85, GamepadBindingEvaluator.ReadAxis("RT", connected));
        Assert.Equal(0.0, GamepadBindingEvaluator.ReadAxis("Unknown", connected));
        Assert.Equal(0.0, GamepadBindingEvaluator.ReadAxis("LStickX", disconnected));
    }

    [Theory]
    [InlineData("A", GamepadButtons.A, true)]
    [InlineData("B", GamepadButtons.B, true)]
    [InlineData("X", GamepadButtons.X, true)]
    [InlineData("Y", GamepadButtons.Y, true)]
    [InlineData("LB", GamepadButtons.LeftShoulder, true)]
    [InlineData("RB", GamepadButtons.RightShoulder, true)]
    [InlineData("Start", GamepadButtons.Start, true)]
    [InlineData("Back", GamepadButtons.Back, true)]
    [InlineData("L3", GamepadButtons.LeftThumb, true)]
    [InlineData("R3", GamepadButtons.RightThumb, true)]
    [InlineData("DPadUp", GamepadButtons.DPadUp, true)]
    [InlineData("DPadDown", GamepadButtons.DPadDown, true)]
    [InlineData("DPadLeft", GamepadButtons.DPadLeft, true)]
    [InlineData("DPadRight", GamepadButtons.DPadRight, true)]
    [InlineData("A", GamepadButtons.B, false)]
    [InlineData("Unknown", GamepadButtons.A, false)]
    public void IsPressed_EvaluatesDigitalButtons(string binding, GamepadButtons buttons, bool expected)
    {
        GamepadState state = new(true, 0, buttons, 0, 0, 0, 0, 0, 0);
        Assert.Equal(expected, GamepadBindingEvaluator.IsPressed(binding, state));
    }

    [Fact]
    public void IsPressed_EvaluatesTriggersAndSticksWithThreshold()
    {
        GamepadState state = new(
            IsConnected: true,
            SlotIndex: 0,
            Buttons: GamepadButtons.None,
            LeftTrigger: 0.44,
            RightTrigger: 0.46,
            LeftThumbX: -0.5,
            LeftThumbY: 0.5,
            RightThumbX: 0.5,
            RightThumbY: -0.5);

        Assert.False(GamepadBindingEvaluator.IsPressed("LT", state));
        Assert.True(GamepadBindingEvaluator.IsPressed("LT", state, threshold: 0.4));
        Assert.True(GamepadBindingEvaluator.IsPressed("RT", state));

        Assert.True(GamepadBindingEvaluator.IsPressed("LStickUp", state));
        Assert.False(GamepadBindingEvaluator.IsPressed("LStickDown", state));
        Assert.True(GamepadBindingEvaluator.IsPressed("LStickLeft", state));
        Assert.False(GamepadBindingEvaluator.IsPressed("LStickRight", state));

        Assert.False(GamepadBindingEvaluator.IsPressed("RStickUp", state));
        Assert.True(GamepadBindingEvaluator.IsPressed("RStickDown", state));
        Assert.False(GamepadBindingEvaluator.IsPressed("RStickLeft", state));
        Assert.True(GamepadBindingEvaluator.IsPressed("RStickRight", state));

        GamepadState disconnected = state with { IsConnected = false };
        Assert.False(GamepadBindingEvaluator.IsPressed("RT", disconnected));
    }

    [Fact]
    public void IsActionPressed_UsesConfiguredMappingOrFallsBackToDefault()
    {
        Dictionary<string, string> mappings = new(StringComparer.Ordinal)
        {
            ["Fire"] = "X",
            ["Blank"] = "   "
        };

        GamepadState xPressed = new(true, 0, GamepadButtons.X, 0, 0, 0, 0, 0, 0);
        GamepadState aPressed = new(true, 0, GamepadButtons.A, 0, 0, 0, 0, 0, 0);

        Assert.True(GamepadBindingEvaluator.IsActionPressed(mappings, "Fire", "A", xPressed));
        Assert.False(GamepadBindingEvaluator.IsActionPressed(mappings, "Fire", "A", aPressed));
        Assert.True(GamepadBindingEvaluator.IsActionPressed(mappings, "Jump", "A", aPressed));
        Assert.True(GamepadBindingEvaluator.IsActionPressed(mappings, "Blank", "A", aPressed));
        Assert.True(GamepadBindingEvaluator.IsActionPressed(null, "Fire", "A", aPressed));
    }

    [Fact]
    public void UserSettings_ControllerPortAssignments_IsBackwardCompatibleWithLegacyJson()
    {
        const string legacyJson = """{"ControllerSlotIndex":1,"ControllerDeadzonePercent":15}""";
        UserSettings? deserialized = JsonSerializer.Deserialize<UserSettings>(legacyJson);

        Assert.NotNull(deserialized);
        Assert.NotNull(deserialized.ControllerPortAssignments);
        Assert.Empty(deserialized.ControllerPortAssignments);
        Assert.Equal(1, deserialized.ControllerSlotIndex);
        Assert.Equal(15, deserialized.ControllerDeadzonePercent);
    }
}
