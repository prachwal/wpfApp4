using System.ComponentModel;
using System.Globalization;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.C128.Services;
using WpfApp4.Modules.C128.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.C128.Tests;

public sealed class C128SessionTests
{
    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }

    private sealed class StubUserSettingsService(UserSettings initial) : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = initial;
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) { Current = settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }

    private sealed class FakeGamepadInputService : IGamepadInputService
    {
        public Dictionary<int, GamepadState> StatesBySlot { get; } = [];
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) =>
            StatesBySlot.TryGetValue(slotIndex, out GamepadState state) ? state : new(false, slotIndex, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        public IReadOnlyList<int> GetConnectedSlots() => [.. StatesBySlot.Where(kv => kv.Value.IsConnected).Select(kv => kv.Key)];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
    }

    [Fact]
    public void SystemRomSetDescribesAllFilesRequiredByTheLoader()
    {
        using var session = new C128EmulatorSession(() => null);
        var files = session.SystemRomFiles("c128");
        Assert.Equal(5, files.Count);
        Assert.Contains(files, file => file.Role == "basic" && file.Paths.Contains("c128/basic.rom"));
        Assert.Contains(files, file => file.Role == "system" && file.Paths.Contains("c128/system.rom"));
        Assert.Contains(files, file => file.Role == "character" && file.Paths.Contains("c128/chargen.rom"));
        Assert.Contains(files, file => file.Role == "c64Basic" && file.Paths.Contains("c64/c64-basic.bin"));
        Assert.Contains(files, file => file.Role == "c64Kernal" && file.Paths.Contains("c64/c64-kernal.bin"));
    }

    [Fact]
    public void MissingRomsDoNotStartMachine()
    {
        using var session = new C128EmulatorSession(() => null);
        Assert.False(session.HasValidRoms);
        Assert.False(session.EnsureInitialized());
        Assert.False(session.StepFrame());
        Assert.False(session.SelectProfile("unknown"));
    }

    [Fact]
    public void SyntheticRomsSupportVideoAndStateRoundTrip()
    {
        using var session = new C128EmulatorSession(() => new(new byte[0x8000], new byte[0x4000],
            new byte[0x2000], new byte[0x2000], new byte[0x2000]));
        Assert.True(session.EnsureInitialized());
        session.SetDisplay80(true);
        Assert.True(session.Display80);
        Assert.Equal(640, session.FrameWidth);
        byte[] state = session.SaveState();
        session.SetDisplay80(false);
        session.LoadState(state);
        Assert.True(session.Display80);
        Assert.False(session.SetJoystick(3, JoystickButtons.Fire));
        Assert.True(session.SetJoystick(2, JoystickButtons.Fire));
    }

    [Fact]
    public void C128ViewModel_RoutesMultipleGamepadSlotsToPort1AndPort2Simultaneously()
    {
        using C128EmulatorSession session = new(() => new(new byte[0x8000], new byte[0x4000],
            new byte[0x2000], new byte[0x2000], new byte[0x2000]));
        UserSettings settings = UserSettings.CreateDefault(AppTheme.System) with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["c128"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        };

        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using C128ViewModel vm = new(session, new StubUserSettingsService(settings), new StubLocalizationService(), gamepad: gamepad);
        _ = session.StepFrame();
        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystick(1));
        Assert.Equal(JoystickButtons.Right, session.GetJoystick(2));
    }
}
