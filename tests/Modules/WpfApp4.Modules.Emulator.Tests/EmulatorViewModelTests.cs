using System.ComponentModel;
using System.Globalization;
using WpfApp4.Configuration;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using WpfApp4.ViewModels.Emulator;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

public sealed class EmulatorViewModelTests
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

    private sealed class StubUserSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => @"C:\Temp\settings.json";
        public event EventHandler<UserSettings>? SettingsChanged { add { } remove { } }
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) { Current = settings; return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) { Current = updater(Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) { Current = UserSettings.CreateDefault(AppTheme.System); return Task.FromResult(Current); }
    }

    private sealed class FakeGamepadInputService : IGamepadInputService
    {
        public GamepadState State { get; set; } = new(false, 0, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) => State with { SlotIndex = slotIndex };
        public IReadOnlyList<int> GetConnectedSlots() => State.IsConnected ? [State.SlotIndex] : [];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => true;
    }

    [Fact]
    public void C64EmulatorSession_StepsFramesAndRendersRasterFrame()
    {
        C64EmulatorSession session = new();
        for (int i = 0; i < 10; i++)
        {
            session.StepFrame();
        }

        uint[] bgra = [];
        (int w, int h, bool updated) = session.CopyFrameBgra(ref bgra);

        Assert.True(updated);
        Assert.Equal(384, w);
        Assert.Equal(272, h);
        Assert.Equal(w * h, bgra.Length);
        Assert.True(session.TotalCycles > 0);
    }

    [Fact]
    public void EmulatorViewModel_SubViewModels_ExposePeripheralsAndPollMappedController()
    {
        C64EmulatorSession session = new();
        StubUserSettingsService settings = new();
        StubLocalizationService loc = new();
        FakeGamepadInputService gamepad = new()
        {
            State = new GamepadState(
                IsConnected: true,
                SlotIndex: 0,
                Buttons: GamepadButtons.DPadUp | GamepadButtons.A,
                LeftTrigger: 0,
                RightTrigger: 0,
                LeftThumbX: 0,
                LeftThumbY: 0,
                RightThumbX: 0,
                RightThumbY: 0)
        };

        using EmulatorViewModel vm = new(session, settings, loc, gamepad);
        Assert.NotNull(vm.Datassette);
        Assert.NotNull(vm.CartridgeSlot);
        Assert.NotNull(vm.Drive1541);
        Assert.NotNull(vm.Controller);

        vm.StepSingleFrameForTest();
        Assert.True(vm.Controller.IsGamepadConnected);
        Assert.True(vm.Controller.UpActive);
        Assert.True(vm.Controller.FireActive);
        Assert.False(vm.Controller.DownActive);

        // Switch controller to Paddle mode and verify analog dial mapping
        vm.Controller.SelectedMode = C64ControlPortMode.Paddle;
        gamepad.State = gamepad.State with { LeftThumbX = 1.0, Buttons = GamepadButtons.A };
        vm.Controller.PollAndApply();
        Assert.True(vm.Controller.IsPaddleMode);
        Assert.Equal(255, vm.Controller.PaddlePosition);
        Assert.True(vm.Controller.FireActive);

        // Switch region PAL -> NTSC and SID 6581 -> 8580
        vm.SelectedRegion = TvStandard.Ntsc;
        Assert.Equal(TvStandard.Ntsc, session.Region);
        vm.SelectedSidModel = SidModel.Mos8580;
        Assert.Equal(SidModel.Mos8580, session.SidModel);

        // Datassette transport commands do not throw when empty
        vm.Datassette.PlayCommand.Execute(null);
        vm.Datassette.StopCommand.Execute(null);
        vm.Datassette.RewindCommand.Execute(null);
        vm.CartridgeSlot.ResetCartridgeCommand.Execute(null);
        vm.Drive1541.LoadDirectoryCommand.Execute(null);

        // Direct keyboard sink methods forward text and PETSCII special keys cleanly
        vm.SendTextInput("PRINT 2+2");
        vm.SendSpecialKey(0x0D);
        vm.SendSpecialKey(0x11); // Cursor Down
        vm.SendSpecialKey(0x14); // DEL
        vm.SendRestoreKey();
        vm.StepSingleFrameForTest();
    }
}
