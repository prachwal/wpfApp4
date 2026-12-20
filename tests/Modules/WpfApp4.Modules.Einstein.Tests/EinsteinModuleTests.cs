using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using Moq;
using WpfApp4.Modules.Einstein;
using WpfApp4.Modules.Einstein.Services;
using WpfApp4.Modules.Einstein.ViewModels;
using WpfApp4.Services;
using WpfApp4.Configuration;

namespace WpfApp4.Modules.Einstein.Tests;

public class EinsteinModuleTests
{
    [Fact]
    public void DiskMountAndLegacyCartridgeStateRestore()
    {
        var localization = new Mock<ILocalizationService>();
        string path = Path.GetTempFileName();
        try
        {
            byte[] disk = new byte[512];
            Encoding.ASCII.GetBytes("MV - CPC").CopyTo(disk, 0);
            disk[0x30] = 1;
            disk[0x31] = 1;
            disk[0x33] = 1;
            Encoding.ASCII.GetBytes("Track-Info").CopyTo(disk, 256);
            File.WriteAllBytes(path, disk);
            using var session = new EinsteinEmulatorSession(localization.Object);
            Assert.True(session.InsertDisk(path, 0));
            JsonObject state = JsonNode.Parse(session.SaveState())!.AsObject();
            state["CartridgePath"] = state["DiskPath"]?.DeepClone();
            state["CartridgeImage"] = state["DiskImage"]?.DeepClone();
            state.Remove("DiskPath");
            state.Remove("DiskImage");
            Assert.True(session.EjectDisk(0));
            session.LoadState(Encoding.UTF8.GetBytes(state.ToJsonString()));
            Assert.Equal(path, session.DiskPath(0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ModuleMetadataTest()
    {
        var module = new EinsteinModule();
        Assert.Equal(EinsteinModule.ModuleId, module.Presentation.Id);
        Assert.Equal("Tatung Einstein", module.Name);
        Assert.Equal(80, module.Presentation.Order);
    }

    [Fact]
    public void ViewModelAndSessionTest()
    {
        var locMock = new Mock<ILocalizationService>();
        locMock.SetupGet(l => l.CurrentCulture).Returns(CultureInfo.InvariantCulture);
        locMock.Setup(l => l.GetString(It.IsAny<string>())).Returns((string k) => k);

        using var session = new EinsteinEmulatorSession(locMock.Object);
        var settings = new StubSettings();

        using var vm = new EinsteinViewModel(session, settings, locMock.Object);
        Assert.Equal(EinsteinModule.ModuleId, vm.MachineId);
        Assert.False(vm.IsDiskInserted);
        Assert.Equal("Einstein_NoDisk", vm.DiskName);
        Assert.Null(vm.MediaError);
        Assert.NotNull(vm.BrowseDiskCommand);
        Assert.NotNull(vm.EjectDisk0Command);

        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.False(vm.InsertDisk("nonexistent.dsk"));
        Assert.Contains(nameof(EinsteinViewModel.IsDiskInserted), changed);
        Assert.Contains(nameof(EinsteinViewModel.DiskName), changed);
        Assert.Contains(nameof(EinsteinViewModel.MediaError), changed);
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
