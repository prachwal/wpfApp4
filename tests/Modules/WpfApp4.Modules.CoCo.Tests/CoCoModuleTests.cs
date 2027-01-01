using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Modules.CoCo.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.CoCo.Tests;

public sealed class CoCoModuleTests
{
    private static readonly int[] ExpectedJoystickPorts = [1, 2];

    [Fact]
    public void WritableDiskIsExclusiveAndControllerDetachReleasesIt()
    {
        string romFolder = Path.Combine(AppContext.BaseDirectory, "roms", "coco");
        Directory.CreateDirectory(romFolder);
        string rom = Path.Combine(romFolder, "disk11.rom");
        bool createdRom = !File.Exists(rom);
        string disk = Path.Combine(Path.GetTempPath(), $"coco-disk-{Guid.NewGuid():N}.dsk");
        try
        {
            if (createdRom) File.WriteAllBytes(rom, new byte[8192]);
            File.WriteAllBytes(disk, new byte[35 * 18 * 256]);
            using CoCoEmulatorSession first = new(new StubLocalization());
            using CoCoEmulatorSession second = new(new StubLocalization());
            Assert.True(first.SetDiskController(true));
            Assert.True(second.SetDiskController(true));
            Assert.True(first.InsertDisk(disk, 0));
            Assert.False(first.InsertDisk(disk, 1));
            Assert.False(second.InsertDisk(disk, 0));
            Assert.Equal(MediaInUseException.MessageKey, second.LastError);
            first.LoadState(first.SaveState());
            Assert.True(first.DiskDrives[0].Writable);
            Assert.True(first.SetDiskController(false));
            Assert.True(second.InsertDisk(disk, 0));
        }
        finally
        {
            File.Delete(disk);
            if (createdRom) File.Delete(rom);
        }
    }

    [Fact]
    public void ModuleMetadata_And_DiRegistrations_AreCorrect()
    {
        CoCoModule module = new();
        Assert.Equal("coco", CoCoModule.ModuleId);
        Assert.Equal("coco", module.Presentation.Id);
        Assert.Equal("TRS-80 CoCo / Dragon 32", module.Name);
        Assert.Equal(76, module.Presentation.Order);
        Assert.Equal("\uE765", module.Presentation.Glyph);
        Assert.Equal("CoCo", module.Presentation.BadgeCaption);
        Assert.Equal("Nav_CoCo", module.Presentation.NavigationLabelKey);

        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        IEmulatorRuntimeController runtime = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        IEmulatorCartridgeController cartridge = scope.ServiceProvider.GetRequiredService<IEmulatorCartridgeController>();
        IEmulatorJoystickController joystick = scope.ServiceProvider.GetRequiredService<IEmulatorJoystickController>();
        IEmulatorProfileSelector profileSelector = scope.ServiceProvider.GetRequiredService<IEmulatorProfileSelector>();
        CoCoViewModel vm = scope.ServiceProvider.GetRequiredService<CoCoViewModel>();

        Assert.Equal("coco", runtime.MachineId);
        Assert.Same(vm, runtime);
        Assert.Same(vm, cartridge);
        Assert.Same(vm, joystick);
        Assert.Same(vm, profileSelector);
        Assert.Equal("Motorola 6809", vm.CpuArchitecture);
        Assert.Equal(".cocostate", vm.StateFileExtension);
        Assert.Equal(ExpectedJoystickPorts, vm.JoystickPorts);
        Assert.NotNull(session_MonitorDefinition(scope.ServiceProvider.GetRequiredService<CoCoEmulatorSession>()));

        static object? session_MonitorDefinition(CoCoEmulatorSession s) => s.MonitorDefinition;
    }

    [Fact]
    public void ViewModel_ProfileSwitching_Cartridge_Joystick_And_Keyboard_WorkCorrectly()
    {
        using CoCoEmulatorSession session = new(new StubLocalization());
        using CoCoViewModel vm = new(session, new StubSettings(), new StubLocalization());

        Assert.Equal("coco", session.SelectedProfileId);
        Assert.Equal(256, session.FrameWidth);
        Assert.Equal(192, session.FrameHeight);

        Assert.True(vm.SelectProfile("dragon32"));
        Assert.Equal("dragon32", vm.SelectedProfileId);
        Assert.Equal("dragon32", session.SelectedProfileId);
        Assert.Equal(256, session.FrameWidth);
        Assert.Equal(192, session.FrameHeight);

        Assert.False(vm.SelectProfile("unknown"));
        Assert.True(vm.SelectProfile("coco"));
        Assert.Equal("coco", session.SelectedProfileId);

        Assert.False(vm.IsCartridgeInserted);
        Assert.False(vm.InsertCartridge("nonexistent.ccc"));

        string cccPath = Path.Combine(Path.GetTempPath(), $"coco-test-{Guid.NewGuid():N}.ccc");
        string romPath = Path.Combine(Path.GetTempPath(), $"coco-test-{Guid.NewGuid():N}.rom");
        string binPath = Path.Combine(Path.GetTempPath(), $"coco-test-{Guid.NewGuid():N}.bin");
        try
        {
            byte[] rom = new byte[16 * 1024];
            rom[0] = 0x86; // LDA #$42
            rom[1] = 0x42;
            rom[2] = 0x12; // NOP
            File.WriteAllBytes(cccPath, rom);
            File.WriteAllBytes(romPath, rom);
            File.WriteAllBytes(binPath, rom);

            Assert.True(vm.InsertCartridge(cccPath));
            Assert.True(vm.IsCartridgeInserted);
            Assert.Equal(Path.GetFileName(cccPath), vm.CartridgeName);
            Assert.Equal(0x86, session.ReadMemory(0xC000, 1)[0]);

            Assert.True(vm.InsertCartridge(romPath));
            Assert.True(vm.IsCartridgeInserted);
            Assert.Equal(Path.GetFileName(romPath), vm.CartridgeName);

            Assert.True(vm.InsertCartridge(binPath));
            Assert.True(vm.IsCartridgeInserted);
            Assert.Equal(Path.GetFileName(binPath), vm.CartridgeName);

            Assert.True(vm.SetJoystick(1, up: true, down: false, left: false, right: false, fire: true));
            Assert.True(vm.SetJoystick(2, up: false, down: true, left: false, right: false, fire: false));
            Assert.False(vm.SetJoystick(3, up: false, down: false, left: false, right: false, fire: false));

            Assert.True(vm.HandleKeyDown(Key.A, ModifierKeys.None));
            Assert.True(vm.HandleKeyDown(Key.Enter, ModifierKeys.None));
            vm.HandleKeyUp(Key.A);
            vm.ReleaseKeys();

            Assert.True(vm.EjectCartridge());
            Assert.False(vm.IsCartridgeInserted);
        }
        finally
        {
            if (File.Exists(cccPath))
            {
                File.Delete(cccPath);
            }

            if (File.Exists(romPath))
            {
                File.Delete(romPath);
            }

            if (File.Exists(binPath))
            {
                File.Delete(binPath);
            }
        }
    }

    [Fact]
    public void SaveState_RoundTrips_Session_And_Rejects_Invalid_Data()
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"coco-state-{Guid.NewGuid():N}.ccc");
        try
        {
            byte[] rom = new byte[16 * 1024];
            rom[0] = 0x86; // LDA #$42
            rom[1] = 0x42;
            rom[2] = 0x12; // NOP
            File.WriteAllBytes(romPath, rom);

            using CoCoEmulatorSession session = new(new StubLocalization());
            Assert.True(session.SelectProfile("dragon32"));
            Assert.True(session.InsertCartridge(romPath));
            session.StepInstruction();

            uint expectedPc = session.ReadRegisters().Single(r => r.Name == "PC").Value;
            uint expectedA = session.ReadRegisters().Single(r => r.Name == "A").Value;
            Assert.Equal(0x42u, expectedA);
            byte[] state = session.SaveState();

            Assert.True(session.SelectProfile("coco"));
            Assert.True(session.EjectCartridge());
            Assert.False(session.IsCartridgeInserted);

            session.LoadState(state);
            Assert.Equal("dragon32", session.SelectedProfileId);
            Assert.Equal(256, session.FrameWidth);
            Assert.Equal(192, session.FrameHeight);
            Assert.True(session.IsCartridgeInserted);
            Assert.Equal(romPath, session.CartridgePath);
            Assert.Equal(expectedPc, session.ReadRegisters().Single(r => r.Name == "PC").Value);
            Assert.Equal(expectedA, session.ReadRegisters().Single(r => r.Name == "A").Value);

            Assert.Throws<InvalidDataException>(() => session.LoadState([1, 2, 3]));
        }
        finally
        {
            if (File.Exists(romPath))
            {
                File.Delete(romPath);
            }
        }
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => GetString(key);
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => string.Format(CurrentCulture, key, args);
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }

    private sealed class StubSettings : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            Current = UserSettings.CreateDefault(AppTheme.System);
            return Task.FromResult(Current);
        }
    }

    [Fact]
    public void HostGamepadForPort_RoutesPort1AndPort2Simultaneously()
    {
        StubSettings settings = new();
        _ = settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["coco"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });
        FakeGamepad gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadDown, 0, 0, 0, 0, 0, 0);

        using CoCoEmulatorSession session = new(new StubLocalization());
        using CoCoViewModel vm = new(session, settings, new StubLocalization(), gamepad);
        _ = session.StepFrame();

        Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Up | WpfApp4.Emu.Abstractions.JoystickButtons.Fire, session.GetGamepadButtons(1));
        Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Down, session.GetGamepadButtons(2));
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
