using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Modules.Amiga;
using WpfApp4.Modules.Amiga.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Amiga.Tests;

public sealed class AmigaModuleTests
{
    [Fact]
    public void ModuleRegistersScopedControllerAndMissingRomDisablesGuestExecution()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        new AmigaModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        AmigaViewModel viewModel = scope.ServiceProvider.GetRequiredService<AmigaViewModel>();
        IEmulatorRuntimeController controller = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        AmigaEmulatorSession session = scope.ServiceProvider.GetRequiredService<AmigaEmulatorSession>();

        Assert.Same(viewModel, controller);
        Assert.Equal("amiga", controller.MachineId);
        Assert.Equal(ProfileIds, session.Profiles.Select(profile => profile.Id));

        AmigaEmulatorSession missingRomSession = new(new StubLocalization(), () => null);
        Assert.False(missingRomSession.HasRom);
        Assert.False(missingRomSession.StepFrame());
        Assert.Equal(0, missingRomSession.TotalCycles);
        byte[] save = missingRomSession.SaveState();
        missingRomSession.Reset(); missingRomSession.LoadState(save);
        Assert.Equal("a500-pal-512k", missingRomSession.SelectedProfileId);
    }
    private static readonly string[] ProfileIds = ["a500-pal-512k", "a500-pal-1m"];

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => GetString(key);
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => key;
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
        { Current=settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        { Current=updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current=UserSettings.CreateDefault(AppTheme.System));
    }
}
