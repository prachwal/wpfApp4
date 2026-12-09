using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Modules.AppleLisa;
using WpfApp4.Modules.AppleLisa.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.AppleLisa.Tests;

public sealed class AppleLisaModuleTests
{
    private static readonly string[] ProfileIds = ["lisa2-5", "lisa2-10"];
    [Fact]
    public void ModuleRegistersScopedControllerAndMissingRomPreventsStepping()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        new AppleLisaModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        AppleLisaViewModel viewModel = scope.ServiceProvider.GetRequiredService<AppleLisaViewModel>();
        IEmulatorRuntimeController controller = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        AppleLisaEmulatorSession session = scope.ServiceProvider.GetRequiredService<AppleLisaEmulatorSession>();

        Assert.Same(viewModel, controller);
        Assert.True(Assert.IsAssignableFrom<IEmulatorSerialHost>(viewModel).SerialController.IsSerialAvailable);
        Assert.Equal("applelisa", controller.MachineId);
        Assert.Equal("Motorola 68000 + Lisa MMU", session.CpuArchitecture);
        Assert.False(session.HasRom);
        Assert.False(session.StepFrame());
        Assert.Equal(0, session.TotalCycles);
        Assert.Equal(ProfileIds, session.Profiles.Select(profile => profile.Id));
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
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
        { Current = settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }
}
