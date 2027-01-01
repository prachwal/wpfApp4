using System.ComponentModel;
using System.Globalization;
using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Modules.Apple2.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2ViewModelTests
{
    private sealed class StubSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = new();
        public string SettingsFilePath => Path.Combine(Path.GetTempPath(), "stub_settings.json");
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }
        public async Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            await SaveAsync(updater(Current), cancellationToken);
            return Current;
        }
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
    public void SelectedProfile_IsPersistedAndRestored()
    {
        StubSettingsService settings = new();
        StubLocalizationService localization = new();
        using Apple2EmulatorSession session = new();
        using (Apple2ViewModel vm = new(session, settings, localization))
        {
            Assert.True(vm.SelectProfile("apple2-plus-prodos"));
            Assert.Equal("apple2-plus-prodos", settings.Current.MachineProfiles["apple2"]);
            Assert.False(vm.SelectProfile("unknown"));
            Assert.Equal("apple2-plus-prodos", settings.Current.MachineProfiles["apple2"]);
        }

        using Apple2EmulatorSession restoredSession = new();
        using Apple2ViewModel restored = new(restoredSession, settings, localization);
        Assert.Equal("apple2-plus-prodos", restored.SelectedProfileId);
        Assert.Equal("apple2-plus-prodos", restored.SelectedProfile?.Id);
    }

    [Fact]
    public async Task SilentypeFirmwareCanBeSelectedBeforeAttachingTheCard()
    {
        string path = Path.Combine(Path.GetTempPath(), $"apple2-silentype-{Guid.NewGuid():N}.bin");
        try
        {
            File.WriteAllBytes(path, new byte[2048]);
            StubSettingsService settings = new();
            using Apple2EmulatorSession session = new();
            using Apple2ViewModel vm = new(session, settings, new StubLocalizationService());

            Assert.False(vm.GetAvailableCardsForSlot(1).Single(card => card.CardId == "silentype").IsEnabled);
            Assert.True(await vm.SelectCardFirmwareAsync("silentype", path));
            Assert.True(vm.CardFirmwareStatus[1].Loaded);
            Assert.Equal(path, settings.Current.MachineFirmwares["apple2"].SilentypeRomPath);
            Assert.True(vm.GetAvailableCardsForSlot(1).Single(card => card.CardId == "silentype").IsEnabled);
            Assert.True(vm.SetSlotCard(1, "silentype"));
            Assert.True(await vm.SelectCardFirmwareAsync("silentype", null));
            Assert.False(vm.CardFirmwareStatus[1].Loaded);
            Assert.Null(session.GetSlotCardId(1));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task JoyportGamepad_MapsMultipleSlotsToPort1AndPort2Simultaneously()
    {
        StubSettingsService settings = new();
        await settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["apple2"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });
        FakeGamepad gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.A, 0, 0, 0.5, 0, 0, 0);

        using Apple2EmulatorSession session = new();
        using Apple2ViewModel vm = new(session, settings, new StubLocalizationService(), gamepad: gamepad);
        Assert.True(vm.SetExpansionAttached(Apple2Expansions.JoyportId, true));
        Assert.Equal([1, 2], vm.JoystickPorts);

        vm.StepSingleFrame();

        Assert.Equal(0x80, session.ReadMemory(0xC061, 1)[0] & 0x80);
        Assert.Equal(0x80, session.ReadMemory(0xC062, 1)[0] & 0x80);

        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        vm.StepSingleFrame();

        Assert.Equal(0x80, session.ReadMemory(0xC061, 1)[0] & 0x80);
        Assert.Equal(0x00, session.ReadMemory(0xC062, 1)[0] & 0x80);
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
