using System.ComponentModel;
using System.Globalization;
using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Modules.Apple2e.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Apple2e.Tests;

public sealed class Apple2eViewModelTests
{
    private sealed class StubSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = new();
        public string SettingsFilePath => Path.Combine(Path.GetTempPath(), "stub_settings.json");
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) { Current = settings; SettingsChanged?.Invoke(this, settings); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
    }

    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;
        public string this[string key] => key;
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => string.Format(CultureInfo.InvariantCulture, key, args);
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }

    [Fact]
    public void SlotCards_ExcludeCardsInstalledInOtherSlots()
    {
        using var session = new Apple2eEmulatorSession();
        using var vm = new Apple2eViewModel(session, new StubSettingsService(), new StubLocalizationService());

        Assert.Equal(7, vm.SlotCards.Count);
        // Default enhanced profile has Disk II in slot 6
        Assert.Equal("disk2", vm.SlotCards[5].SelectedCardId);
        Assert.DoesNotContain(vm.SlotCards[0].AvailableCards, o => o.CardId == "disk2");

        // Install Mockingboard in slot 4 -> excluded from slot 1 available cards
        vm.SlotCards[3].SelectedCardId = Apple2eExpansions.MockingboardId;
        Assert.True(session.HasMockingboardCard);
        Assert.DoesNotContain(vm.SlotCards[0].AvailableCards, o => o.CardId == Apple2eExpansions.MockingboardId);

        // Remove from slot 4 -> available again in slot 1
        vm.SlotCards[3].SelectedCardId = null;
        Assert.False(session.HasMockingboardCard);
        Assert.Contains(vm.SlotCards[0].AvailableCards, o => o.CardId == Apple2eExpansions.MockingboardId);
    }

    [Fact]
    public void ExpansionsAndJoystick_UpdateViewModelAndSession()
    {
        using var session = new Apple2eEmulatorSession();
        using var vm = new Apple2eViewModel(session, new StubSettingsService(), new StubLocalizationService());

        Assert.Equal([1], vm.JoystickPorts);
        Assert.True(vm.SetExpansionAttached(Apple2eExpansions.JoyportId, true));
        Assert.Equal([1, 2], vm.JoystickPorts);
        Assert.True(vm.SetJoystick(1, true, false, false, true, true));
        Assert.True(vm.SetExpansionAttached(Apple2eExpansions.JoyportId, false));
        Assert.Equal([1], vm.JoystickPorts);
    }

    [Fact]
    public async Task JoyportGamepad_MapsMultipleSlotsToPort1AndPort2Simultaneously()
    {
        StubSettingsService settings = new();
        await settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["apple2e"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });
        FakeGamepad gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.A, 0, 0, 0.5, 0, 0, 0);

        using var session = new Apple2eEmulatorSession();
        using var vm = new Apple2eViewModel(session, settings, new StubLocalizationService(), gamepad: gamepad);
        Assert.True(vm.SetExpansionAttached(Apple2eExpansions.JoyportId, true));
        Assert.Equal([1, 2], vm.JoystickPorts);

        vm.StepSingleFrame();

        Assert.True(session.GetGameButton(0));
        Assert.True(session.GetGameButton(1));

        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        vm.StepSingleFrame();

        Assert.True(session.GetGameButton(0));
        Assert.False(session.GetGameButton(1));
    }

    private sealed class FakeGamepad : IGamepadInputService
    {
        public Dictionary<int, GamepadState> StatesBySlot { get; } = [];
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) =>
            StatesBySlot.TryGetValue(slotIndex, out GamepadState state) ? state : new(false, slotIndex, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        public IReadOnlyList<int> GetConnectedSlots() => [.. StatesBySlot.Keys];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
    }
}
