using System.IO;
using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Modules.MegaDrive;
using WpfApp4.Modules.MegaDrive.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.MegaDrive.Tests;

public sealed class MegaDriveModuleTests
{
    [Fact]
    public void ModuleRegistersScopedRuntimeAndCartridgeContractsAndStateRoundTrips()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        new MegaDriveModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IEmulatorRuntimeController runtime = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        IEmulatorCartridgeController cartridge = scope.ServiceProvider.GetRequiredService<IEmulatorCartridgeController>();
        MegaDriveEmulatorSession session = scope.ServiceProvider.GetRequiredService<MegaDriveEmulatorSession>();

        Assert.Equal("megadrive", runtime.MachineId);
        Assert.Same(scope.ServiceProvider.GetRequiredService<MegaDriveViewModel>(), runtime);
        Assert.Same(runtime, cartridge);
        Assert.Equal("Motorola 68000 + Zilog Z80", ((MegaDriveViewModel)runtime).CpuArchitecture);
        Assert.Equal(2, session.Profiles.Count);
        byte[] state = session.SaveState();
        session.Reset();
        session.LoadState(state);
        Assert.Equal("megadrive-ntsc", session.SelectedProfileId);
    }

    [Fact]
    public void CartridgeInsertUsesReadOnlyMediaOwnershipAndSaveStateRestoresIt()
    {
        string path = Path.Combine(Path.GetTempPath(), $"megadrive-{Guid.NewGuid():N}.bin");
        byte[] image = new byte[0x8000];
        image[1] = 0xFF; image[4] = 0; image[5] = 0; image[6] = 2;
        image[0x200] = 0x60; image[0x201] = 0xFE;
        File.WriteAllBytes(path, image);
        try
        {
            using MegaDriveEmulatorSession session = new(new StubLocalization());
            Assert.True(session.InsertCartridge(path));
            Assert.True(session.IsCartridgeInserted);
            Assert.Equal(new MediaUse("cartridge", path, false), Assert.Single(session.MediaInUse));
            Assert.False(session.StepFrame());
            Assert.True(session.TotalCycles > 0);
            byte[] state = session.SaveState();
            Assert.True(session.EjectCartridge());
            session.LoadState(state);
            Assert.True(session.IsCartridgeInserted);
            Assert.Equal(path, session.CartridgePath);
        }
        finally { File.Delete(path); }
    }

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
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) { Current = settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }
}
