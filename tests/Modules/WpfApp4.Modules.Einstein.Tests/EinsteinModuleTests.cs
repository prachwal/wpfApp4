using System.ComponentModel;
using System.Globalization;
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
        locMock.Setup(l => l.GetString(It.IsAny<string>())).Returns((string k) => k);

        using var session = new EinsteinEmulatorSession(locMock.Object);
        var settings = new StubSettings();

        using var vm = new EinsteinViewModel(session, settings, locMock.Object);
        Assert.Equal(EinsteinModule.ModuleId, vm.MachineId);
        Assert.False(vm.IsCartridgeInserted);
        Assert.Equal("Einstein_NoDisk", vm.CartridgeName);
        Assert.Null(vm.MediaError);
        Assert.NotNull(vm.BrowseCartridgeCommand);
        Assert.NotNull(vm.EjectCartridgeCommand);

        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.False(vm.InsertCartridge("nonexistent.dsk"));
        Assert.Contains(nameof(EinsteinViewModel.IsCartridgeInserted), changed);
        Assert.Contains(nameof(EinsteinViewModel.CartridgeName), changed);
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
