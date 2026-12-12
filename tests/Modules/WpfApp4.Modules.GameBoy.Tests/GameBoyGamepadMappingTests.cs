using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using WpfApp4.Configuration;
using WpfApp4.Emu.Devices.GameBoy;
using WpfApp4.Modules.GameBoy;
using WpfApp4.Modules.GameBoy.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.GameBoy.Tests;

public sealed class GameBoyGamepadMappingTests
{
    [Fact]
    public void MapsPadKeyboardAndRemoteInputsTogetherAndReleasesEachSourceIndependently()
    {
        UserSettings settings = new()
        {
            ControllerSlotIndex = 2,
            ControllerDeadzonePercent = 20
        };
        var settingsService = new StubUserSettingsService(settings);
        var localization = new TestLocalization();
        var gamepad = new FakeGamepadInputService(Connected(
            GamepadButtons.DPadRight | GamepadButtons.Start));
        using var session = new GameBoyEmulatorSession(localization);
        using var viewModel = new GameBoyViewModel(session, settingsService, localization, gamepad);
        string romPath = CreateInputTestRom();

        try
        {
            Assert.True(viewModel.InsertCartridge(romPath));
            Assert.True(viewModel.HandleKeyDown(Key.Up, ModifierKeys.None));
            Assert.True(viewModel.HandleKeyDown(Key.X, ModifierKeys.None));
            Assert.True(viewModel.HandleKeyDown(Key.LeftShift, ModifierKeys.None));
            Assert.True(viewModel.SetJoystick(1, up: false, down: false, left: true, right: false, fire: true));

            session.StepFrame();

            Assert.Equal(0xE8, session.ReadMemory(0xC000, 1)[0]);
            Assert.Equal(0xD0, session.ReadMemory(0xC001, 1)[0]);
            Assert.Equal(2, gamepad.LastSlotIndex);
            Assert.Equal(0.2, gamepad.LastDeadzone);

            Assert.True(viewModel.SetJoystick(1, up: false, down: false, left: false, right: false, fire: false));
            session.StepFrame();

            Assert.Equal(0xEA, session.ReadMemory(0xC000, 1)[0]);
            Assert.Equal(0xD1, session.ReadMemory(0xC001, 1)[0]);

            gamepad.State = new GamepadState(false, 2, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
            session.StepFrame();

            Assert.Equal(0xEB, session.ReadMemory(0xC000, 1)[0]);
            Assert.Equal(0xD9, session.ReadMemory(0xC001, 1)[0]);
        }
        finally
        {
            File.Delete(romPath);
        }
    }

    [Fact]
    public void MapGamepad_UsesSavedNesTargetBindings()
    {
        UserSettings settings = new()
        {
            ControllerTargetMappings = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
            {
                ["nes"] = new(StringComparer.Ordinal)
                {
                    ["Up"] = "LStickUp",
                    ["Down"] = "DPadDown",
                    ["Left"] = "LStickLeft",
                    ["Right"] = "DPadRight",
                    ["A"] = "Y",
                    ["B"] = "X",
                    ["Select"] = "RB",
                    ["Start"] = "LB"
                }
            }
        };
        GamepadState state = Connected(
            GamepadButtons.DPadDown | GamepadButtons.DPadRight | GamepadButtons.Y | GamepadButtons.X
            | GamepadButtons.RightShoulder | GamepadButtons.LeftShoulder,
            leftThumbX: -0.75,
            leftThumbY: 0.75);

        Assert.Equal(
            GameBoyButtons.Up | GameBoyButtons.Down | GameBoyButtons.Left | GameBoyButtons.Right
            | GameBoyButtons.A | GameBoyButtons.B | GameBoyButtons.Select | GameBoyButtons.Start,
            GameBoyViewModel.MapGamepad(settings, state));
    }

    [Fact]
    public void MapGamepad_UsesLegacyMappingOnlyForSelectedNesTarget()
    {
        UserSettings settings = new()
        {
            ControllerTargetProfileId = "nes",
            ControllerMappings = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["A"] = "Y"
            }
        };

        Assert.Equal(GameBoyButtons.A, GameBoyViewModel.MapGamepad(settings, Connected(GamepadButtons.Y)));
        Assert.Equal(GameBoyButtons.None, GameBoyViewModel.MapGamepad(settings, Connected(GamepadButtons.A)));
    }

    [Fact]
    public void MapGamepad_DisconnectedControllerHasNoPressedButtons()
    {
        GamepadState disconnected = new(false, 0,
            GamepadButtons.DPadUp | GamepadButtons.A | GamepadButtons.B | GamepadButtons.Start, 0, 0, 0, 0, 0, 0);

        Assert.Equal(GameBoyButtons.None, GameBoyViewModel.MapGamepad(new UserSettings(), disconnected));
    }

    private static GamepadState Connected(GamepadButtons buttons, double leftThumbX = 0, double leftThumbY = 0) =>
        new(true, 0, buttons, 0, 0, leftThumbX, leftThumbY, 0, 0);

    private static string CreateInputTestRom()
    {
        string path = Path.Combine(Path.GetTempPath(), $"gameboy-gamepad-{Guid.NewGuid():N}.gb");
        byte[] rom = new byte[0x8000];
        byte[] program =
        [
            0x3E, 0x20, 0xE0, 0x00, 0xF0, 0x00, 0xEA, 0x00, 0xC0,
            0x3E, 0x10, 0xE0, 0x00, 0xF0, 0x00, 0xEA, 0x01, 0xC0,
            0xC3, 0x00, 0x01
        ];
        Array.Copy(program, 0, rom, 0x0100, program.Length);
        File.WriteAllBytes(path, rom);
        return path;
    }

    private sealed class FakeGamepadInputService(GamepadState state) : IGamepadInputService
    {
        public GamepadState State { get; set; } = state;
        public int LastSlotIndex { get; private set; }
        public double LastDeadzone { get; private set; }

        public GamepadState GetState(int slotIndex, double deadzone = 0.12)
        {
            LastSlotIndex = slotIndex;
            LastDeadzone = deadzone;
            return State with { SlotIndex = slotIndex };
        }

        public IReadOnlyList<int> GetConnectedSlots() => State.IsConnected ? [State.SlotIndex] : [];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
    }

    private sealed class StubUserSettingsService(UserSettings current) : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = current;
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged { add { } remove { } }
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            return Task.FromResult(settings);
        }

        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            return Task.FromResult(Current);
        }

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            Current = new UserSettings();
            return Task.FromResult(Current);
        }
    }

    private sealed class TestLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => string.Format(CurrentCulture, key, args);
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }
}
