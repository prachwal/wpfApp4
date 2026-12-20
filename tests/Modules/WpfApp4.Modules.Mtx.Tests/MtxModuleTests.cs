using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Modules.Mtx;
using WpfApp4.Modules.Mtx.Services;
using WpfApp4.Modules.Mtx.ViewModels;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Mtx.Tests;

public class MtxModuleTests
{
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
