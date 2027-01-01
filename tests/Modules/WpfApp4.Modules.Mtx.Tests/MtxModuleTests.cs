using WpfApp4.Emu.Abstractions.Configuration.Machines;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Input;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Machines.Mtx;
using WpfApp4.Modules.Mtx;
using WpfApp4.Modules.Mtx.Services;
using WpfApp4.Modules.Mtx.ViewModels;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Mtx.Tests;

public class MtxModuleTests
{
    private static readonly string[] SystemRomFiles = ["os.rom", "paged.rom"];

    [Fact]
    public void ConfigurationReportsTheLocalSystemRomFiles()
    {
        StubLocalization loc = new();
        using MtxEmulatorSession session = new(loc);
        using MtxViewModel vm = new(session, new StubSettings(), loc);
        var status = Assert.Single(vm.RomSets.Status(MtxMachine.ProfileMtx512));
        string[] missing = [.. SystemRomFiles
            .Where(file => !File.Exists(Path.Combine(AppContext.BaseDirectory, "roms", "mtx", file)))];
        Assert.Equal(missing.Length == 0, status.IsAvailable);
        Assert.Equal(missing.Length, status.Missing.Count);
        Assert.Equal(2, status.Spec.Files.Count);
    }

    [Fact]
    public void ConfigurationAppliesExistingProfileOnResetAndKeepsActiveOnRefusal()
    {
        StubLocalization loc = new();
        using MtxEmulatorSession session = new(loc);
        using MtxViewModel vm = new(session, new StubSettings(), loc);
        Assert.True(vm.PowerOn());
        var target = vm.Catalog.Presets.Single(p => p.Id == MtxMachine.ProfileMtx500);
        Assert.True(vm.SetConfiguration(target));
        Assert.NotEqual(target.BoardKey, vm.ActiveConfiguration!.BoardKey);
        Assert.True(vm.Reset());
        Assert.Equal(MtxMachine.ProfileMtx500, session.SelectedProfileId);
        Assert.Equal(target.BoardKey, vm.ActiveConfiguration!.BoardKey);
        Assert.True(vm.SetConfiguration(target.WithNumberParameter(MachineConfiguration.RamParameter, 123)));
        Assert.True(vm.Reset());
        Assert.NotNull(vm.ConfigurationRefusal);
        Assert.Equal(MtxMachine.ProfileMtx500, session.SelectedProfileId);
        _ = vm.PowerOff();
    }

    [Fact]
    public void SaveControlsFollowDiskWritePermissions()
    {
        string path = Path.Combine(Path.GetTempPath(), "wpfapp4-mtx-" + Guid.NewGuid().ToString("N") + ".dsk");
        File.WriteAllBytes(path, new byte[163840]);
        try
        {
            var loc = new StubLocalization();
            using MtxEmulatorSession session = new(loc);
            using MtxViewModel vm = new(session, new StubSettings(), loc);
            Assert.False(vm.CanSaveDisk0);
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            Assert.True(vm.InsertDisk(path));
            Assert.False(vm.CanSaveDisk0);
            Assert.True(vm.EjectDisk());
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            Assert.True(vm.InsertDisk(path));
            Assert.True(vm.CanSaveDisk0);
            Assert.False(vm.CanSaveDisk1);
            Assert.False(vm.CanSaveDisk2);
            Assert.False(vm.CanSaveDisk3);
            Assert.True(vm.EjectDisk());
            Assert.False(vm.CanSaveDisk0);
        }
        finally
        {
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            File.Delete(path);
        }
    }

    [Fact]
    public void ImageDiskMediaSurvivesSessionRestoreAndSave()
    {
        string directory = Path.Combine(Path.GetTempPath(), "wpfapp4-mtx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "disk.imd");
        byte[] image = [.. "IMD test"u8, 0x1a, 2, 0, 0, 1, 0, 1, 2, 0x11];
        File.WriteAllBytes(path, image);
        try
        {
            using var session = new MtxEmulatorSession(new StubLocalization());
            Assert.True(session.InsertDisk(path));
            var state = JsonSerializer.Deserialize<MtxSaveState>(session.SaveState())!;
            var disk = state.DiskStates![0]!;
            disk.Data[^1] = 0x42;
            state.DiskStates[0] = disk with { Dirty = true };
            session.LoadState(JsonSerializer.SerializeToUtf8Bytes(state));
            Assert.Equal((true, true), session.DiskFlags(0));
            Assert.True(session.SaveDisk(0));
            Assert.Equal(0x42, File.ReadAllBytes(session.DiskPath(0)!)[^1]);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void ReadOnlyDiskCannotBeSaved()
    {
        string path = Path.Combine(Path.GetTempPath(), "wpfapp4-mtx-" + Guid.NewGuid().ToString("N") + ".dsk");
        File.WriteAllBytes(path, new byte[163840]);
        try
        {
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            using var session = new MtxEmulatorSession(new StubLocalization());
            Assert.True(session.InsertDisk(path));
            Assert.Equal((false, false), session.DiskFlags(0));
            Assert.False(session.SaveDisk(0));
            Assert.True(session.EjectDisk());
        }
        finally
        {
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(163840)]
    [InlineData(327680)]
    [InlineData(655360)]
    public void RestoredDirtyDiskPreservesExternalChangesAndRemounts(int size)
    {
        string directory = Path.Combine(Path.GetTempPath(), "wpfapp4-mtx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "disk.dsk");
            File.WriteAllBytes(path, new byte[size]);
            using var session = new MtxEmulatorSession(new StubLocalization());
            Assert.True(session.InsertDisk(path));
            var state = JsonSerializer.Deserialize<MtxSaveState>(session.SaveState())!;
            var disk = state.DiskStates![0]!;
            disk.Data[0] = 0x42;
            state.DiskStates[0] = disk with { Dirty = true };
            byte[] external = new byte[size];
            external[0] = 0x99;
            File.WriteAllBytes(path, external);
            session.LoadState(JsonSerializer.SerializeToUtf8Bytes(state));
            Assert.Equal((true, true), session.DiskFlags(0));
            Assert.True(session.SaveDisk(0));
            string saved = session.DiskPath(0)!;
            Assert.NotEqual(path, saved);
            Assert.Equal(0x99, File.ReadAllBytes(path)[0]);
            Assert.Equal(0x42, File.ReadAllBytes(saved)[0]);
            Assert.True(session.EjectDisk());
            Assert.True(session.InsertDisk(saved));
            Assert.Equal((true, false), session.DiskFlags(0));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void HdxWritesSurvivePowerCycleAndPreserveAnExternallyChangedImage()
    {
        string directory = Directory.CreateTempSubdirectory("wpfapp4-mtx-hdx-").FullName;
        try
        {
            string path = Path.Combine(directory, "disk.raw");
            File.WriteAllBytes(path, new byte[256]);
            using MtxEmulatorSession session = new(new StubLocalization());
            Assert.False(session.InsertHardDisk(path, writable: true));

            var machine = MtxMachine.Create();
            var boot = new byte[MtxBus.RomSize];
            byte[] program =
            [
                0x3e, 1, 0xd3, 0x24, // Select SASI target 0.
                0x3e, 0x40, 0xd3, 0x22, 0xaf, 0xd3, 0x22,
                0x3e, 0x0a, 0xd3, 0x24, // WRITE (6), one block at LBA 0.
                0xaf, 0xd3, 0x24, 0xd3, 0x24, 0xd3, 0x24, 0x3e, 1, 0xd3, 0x24, 0xaf, 0xd3, 0x24,
                0x06, 0, 0x3e, 0x42, 0xd3, 0x24, 0x10, 0xfc, 0x76
            ];
            program.CopyTo(boot, 0);
            machine.Bus.SetFdxAttached(true, boot);
            machine.Reset();
            var state = new MtxSaveState(1, 0, machine.Capture(), null, null);
            session.LoadState(JsonSerializer.SerializeToUtf8Bytes(state));
            Assert.True(session.InsertHardDisk(path, writable: false), session.LastError);
            Assert.False(session.HardDisk!.IsWritable);
            session.StepFrame();
            Assert.True(session.EjectHardDisk(), session.LastError);
            Assert.All(File.ReadAllBytes(path), value => Assert.Equal(0, value));

            Assert.True(session.InsertHardDisk(path, writable: true), session.LastError);
            session.PowerCycle();
            session.StepFrame();
            Assert.False(session.SetFdxAttached(false));
            File.WriteAllBytes(path, [0x99]);
            Assert.True(session.EjectHardDisk(), session.LastError);
            Assert.Equal(0x99, Assert.Single(File.ReadAllBytes(path)));
            string conflict = Assert.Single(Directory.GetFiles(directory, "disk.conflict-*.raw"));
            byte[] saved = File.ReadAllBytes(conflict);
            Assert.Equal(256, saved.Length);
            Assert.All(saved, value => Assert.Equal(0x42, value));
            Assert.Null(session.HardDisk!.ImageName);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void MtxModuleHasCorrectIdAndOrder()
    {
        var module = new MtxModule();
        Assert.Equal("mtx", MtxModule.ModuleId);
        Assert.Equal("mtx", module.Presentation.Id);
        Assert.Equal(81, module.Presentation.Order);
    }

    [Fact]
    public void ViewModelCartridgeAndCommandsWorkCorrectly()
    {
        StubLocalization loc = new();
        using MtxEmulatorSession session = new(loc);
        using MtxViewModel vm = new(session, new StubSettings(), loc);

        Assert.False(vm.IsCartridgeInserted);
        Assert.Equal("Mtx_NoCartridge", vm.CartridgeName);
        Assert.Null(vm.MediaError);
        Assert.NotNull(vm.BrowseCartridgeCommand);
        Assert.NotNull(vm.EjectCartridgeCommand);

        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.False(vm.InsertCartridge("nonexistent.rom"));
        Assert.Contains(nameof(MtxViewModel.IsCartridgeInserted), changed);
        Assert.Contains(nameof(MtxViewModel.CartridgeName), changed);
        Assert.Contains(nameof(MtxViewModel.MediaError), changed);

        Assert.IsAssignableFrom<IMatrixKeyboard>(session);
        Assert.True(vm.HandleKeyDown(Key.A, ModifierKeys.None));
        Assert.False(vm.HandleKeyDown(Key.F12, ModifierKeys.None));
        vm.HandleKeyUp(Key.A);
        vm.ReleaseKeys();
    }

    [Fact]
    public void MultiGamepadPortsRouteSimultaneouslyAndPreserveRemoteInput()
    {
        StubSettings settings = new();
        settings.Current.ControllerPortAssignments[MtxModule.ModuleId] =
        [
            new GamepadPortAssignment(1, 0),
            new GamepadPortAssignment(2, 1)
        ];
        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using MtxEmulatorSession session = new(new StubLocalization());
        using MtxViewModel vm = new(session, settings, new StubLocalization(), gamepadInputService: gamepad);

        Assert.True(vm.SetJoystick(2, up: false, down: true, left: false, right: false, fire: false));
        _ = session.StepFrame();

        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystickButtons(1));
        Assert.Equal(JoystickButtons.Right | JoystickButtons.Down, session.GetJoystickButtons(2));
    }

    private sealed class FakeGamepadInputService : IGamepadInputService
    {
        public Dictionary<int, GamepadState> StatesBySlot { get; } = [];
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) =>
            StatesBySlot.TryGetValue(slotIndex, out GamepadState state)
                ? state
                : new GamepadState(false, slotIndex, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        public IReadOnlyList<int> GetConnectedSlots() => [.. StatesBySlot.Where(kv => kv.Value.IsConnected).Select(kv => kv.Key)];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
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
}
