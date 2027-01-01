using System.ComponentModel;
using System.Globalization;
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

    [Fact]
    public void RoutesMultipleSlotsToPort1AndPort2Simultaneously()
    {
        StubLocalization localization = new();
        UserSettings settings = UserSettings.CreateDefault(AppTheme.System) with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["nes"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        };
        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight | GamepadButtons.Start, 0, 0, 0, 0, 0, 0);

        using NesEmulatorSession session = new(localization);
        using NesViewModel vm = new(session, new StubUserSettingsService(settings), localization, gamepad);

        _ = session.StepFrame();
        Assert.Equal(NesButton.Up | NesButton.A, session.GetGamepadButtons(1));
        Assert.Equal(NesButton.Right | NesButton.Start, session.GetGamepadButtons(2));
    }

    private sealed class FakeGamepadInputService : IGamepadInputService
    {
        public Dictionary<int, GamepadState> StatesBySlot { get; } = [];
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) =>
            StatesBySlot.TryGetValue(slotIndex, out GamepadState state) ? state : new(false, slotIndex, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        public IReadOnlyList<int> GetConnectedSlots() => [.. StatesBySlot.Where(kv => kv.Value.IsConnected).Select(kv => kv.Key)];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
    }

    private sealed class StubUserSettingsService(UserSettings current) : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = current;
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged { add { } remove { } }
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) { Current = settings; return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) { Current = updater(Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => key;
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }
}
