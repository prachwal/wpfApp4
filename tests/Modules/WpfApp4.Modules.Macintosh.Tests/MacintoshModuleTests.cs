using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Behaviors;
using WpfApp4.Modules.Macintosh;
using WpfApp4.Modules.Macintosh.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Macintosh.Tests;

public sealed class MacintoshModuleTests
{
    [Fact]
    public void ModuleRegistersScopedRuntimeControllerAndSessionRestoresSnapshot()
    {
        StubLocalization localization = new();
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService>(localization);
        new MacintoshModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IEmulatorRuntimeController controller = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        MacintoshEmulatorSession session = scope.ServiceProvider.GetRequiredService<MacintoshEmulatorSession>();

        Assert.Equal("macintosh", controller.MachineId);
        Assert.Equal("Motorola 68000", ((MacintoshViewModel)controller).CpuArchitecture);
        Assert.IsAssignableFrom<IHostMouseSink>(controller);
        Assert.Same(scope.ServiceProvider.GetRequiredService<MacintoshViewModel>(), controller);
        Assert.Equal(3, session.Profiles.Count);
        byte[] state = session.SaveState();
        session.Reset();
        session.LoadState(state);
        Assert.Equal("mac-128k", session.SelectedProfileId);
    }

    [Fact]
    public void HasRomCachesProbeUntilProfileChangeOrPowerCycle()
    {
        int calls = 0;
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => { calls++; return null; });
        Assert.Equal(1, calls);
        Assert.False(session.HasRom);
        Assert.False(session.HasRom);
        Assert.Equal(1, calls);
        Assert.True(session.SelectProfile("mac-plus"));
        Assert.False(session.HasRom);
        Assert.Equal(2, calls);
        session.PowerCycle();
        Assert.Equal(3, calls);
    }

    [Fact]
    public void TypeTextQueuesSupportedKeyboardCharactersAndRejectsUnsupportedOnes()
    {
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
        Assert.True(session.TypeText("aA0\r"));
        Assert.False(session.TypeText("a🙂"));
    }

    [Fact]
    public void MouseInputIsAcceptedWithoutRom()
    {
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
        Assert.False(session.HasRom);
        Assert.True(session.SetMouse(4, -3, leftButton: true));
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => GetString(key);
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key switch
        {
            "Macintosh_Profile_128K" => "Macintosh 128K",
            "Macintosh_Profile_512K" => "Macintosh 512K",
            "Macintosh_Profile_Plus" => "Macintosh Plus",
            _ => key
        };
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
