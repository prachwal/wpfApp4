using System.ComponentModel;
using System.Globalization;
using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.C128;
using WpfApp4.Modules.C128.Services;
using WpfApp4.Modules.C128.ViewModels;
using WpfApp4.Services;
using WpfApp4.ViewModels;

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

    [Fact]
    public void C128ViewModel_ConfiguresMixedDrivesAndValidatesMissingRoms()
    {
        byte[] fake1571Rom = new byte[0x8000];
        fake1571Rom[0] = 0x4C; fake1571Rom[1] = 0x00; fake1571Rom[2] = 0x80;
        fake1571Rom[0x7FFC] = 0x00; fake1571Rom[0x7FFD] = 0x80;

        byte[]? RomLookup(string folder, string file, int size) =>
            folder == "c128" && file == "1571.rom" && size == 0x8000 ? fake1571Rom : null;

        using C128EmulatorSession session = new(
            () => new(new byte[0x8000], new byte[0x4000], new byte[0x2000], new byte[0x2000], new byte[0x2000]),
            RomLookup,
            new StubLocalizationService());
        using C128ViewModel vm = new(session, new StubUserSettingsService(UserSettings.CreateDefault(AppTheme.System)), new StubLocalizationService());

        Assert.Equal(4, vm.Drives.Count);
        Assert.Equal(C128DriveType.Physical1571, vm.Drives[0].SelectedDriveType);
        Assert.Equal(C128DriveType.None, vm.Drives[1].SelectedDriveType);

        // Configure slot 1 (#9) as Hle1541 and verify Physical1541 rejects when 1541 ROM is absent.
        Assert.True(vm.SetDriveType(1, C128DriveType.Hle1541));
        Assert.Equal(C128DriveType.Hle1541, vm.Drives[1].SelectedDriveType);
        Assert.True(vm.Drives[1].CanInsert);

        Assert.False(vm.SetDriveType(2, C128DriveType.Physical1541));
        Assert.Equal(C128DriveType.None, vm.Drives[2].SelectedDriveType);
        Assert.False(string.IsNullOrEmpty(vm.DriveError));

        // Switch slot 0 back to Hle1541 too.
        Assert.True(vm.SetDriveType(0, C128DriveType.Hle1541));
        Assert.Equal(C128DriveType.Hle1541, vm.Drives[0].SelectedDriveType);
        Assert.Null(vm.DriveError);
    }

    [Fact]
    public void C128ViewModel_InsertsAndEjectsMediaIndependentlyOnSlot0AndSlot1()
    {
        string d64Slot0 = Path.Combine(Path.GetTempPath(), $"c128-vm-s0-{Guid.NewGuid():N}.d64");
        string d64Slot1 = Path.Combine(Path.GetTempPath(), $"c128-vm-s1-{Guid.NewGuid():N}.d64");
        File.WriteAllBytes(d64Slot0, new byte[174_848]);
        File.WriteAllBytes(d64Slot1, new byte[174_848]);

        try
        {
            using C128EmulatorSession session = new(
                () => new(new byte[0x8000], new byte[0x4000], new byte[0x2000], new byte[0x2000], new byte[0x2000]),
                (_, _, _) => null,
                new StubLocalizationService());
            using C128ViewModel vm = new(session, new StubUserSettingsService(UserSettings.CreateDefault(AppTheme.System)), new StubLocalizationService());

            Assert.True(vm.SetDriveType(1, C128DriveType.Hle1541));
            Assert.True(vm.InsertDisk(d64Slot0, 0));
            Assert.True(vm.InsertDisk(d64Slot1, 1));

            Assert.True(vm.HasDisk);
            Assert.Equal(Path.GetFileName(d64Slot0), vm.DiskName);
            Assert.True(vm.Drives[0].HasDisk);
            Assert.True(vm.Drives[1].HasDisk);
            Assert.Equal(Path.GetFileName(d64Slot1), vm.Drives[1].DiskName);
            Assert.Equal(d64Slot0, vm.DiskDrives[0].Path);
            Assert.Equal(d64Slot1, vm.DiskDrives[1].Path);

            Assert.True(vm.EjectDisk(0));
            Assert.False(vm.HasDisk);
            Assert.False(vm.Drives[0].HasDisk);
            Assert.True(vm.Drives[1].HasDisk);

            Assert.True(vm.EjectDisk(1));
            Assert.False(vm.Drives[1].HasDisk);
        }
        finally
        {
            File.Delete(d64Slot0);
            File.Delete(d64Slot1);
        }
    }

    [Fact]
    public void C128ViewModel_ExposesIecPrinterAndUserPortSerialHost()
    {
        using C128EmulatorSession session = new(
            () => new(new byte[0x8000], new byte[0x4000], new byte[0x2000], new byte[0x2000], new byte[0x2000]),
            (_, _, _) => null,
            new StubLocalizationService());
        using C128ViewModel vm = new(session, new StubUserSettingsService(UserSettings.CreateDefault(AppTheme.System)), new StubLocalizationService());

        IEmulatorPrinterController printerController = Assert.IsAssignableFrom<IEmulatorPrinterController>(vm);
        IPrinterExpansionHost expansionHost = Assert.IsAssignableFrom<IPrinterExpansionHost>(vm);
        IEmulatorSerialHost serialHost = Assert.IsAssignableFrom<IEmulatorSerialHost>(vm);

        Assert.Same(vm.Serial, serialHost.SerialController);
        Assert.True(vm.Serial.IsSerialAvailable);
        Assert.NotNull(vm.PrinterPanel);
        Assert.Null(printerController.PrinterStatus);

        string printerId = vm.PrinterPanel.PrinterChoices.First(c => !string.IsNullOrEmpty(c.Id)).Id;
        Assert.True(expansionHost.SetPrinter(printerId, true));
        Assert.NotNull(printerController.PrinterStatus);
        Assert.Equal(printerId, printerController.PrinterStatus!.ProfileId);

        Assert.True(session.EnsureInitialized());
        Assert.True(expansionHost.SetPrinter(printerId, false));
        Assert.Null(printerController.PrinterStatus);
    }
}
