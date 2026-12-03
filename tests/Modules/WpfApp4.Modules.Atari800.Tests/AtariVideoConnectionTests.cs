using System.ComponentModel;
using System.Globalization;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Atari800;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Modules.Atari800.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Atari800.Tests;

public sealed class AtariVideoConnectionTests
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

    private sealed class StubUserSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => @"C:\Temp\settings.json";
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
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }
    }

    // Blank ROMs of the right size: the machine is built and its bus configured, but the CPU never runs here.
    private static void ReconfigureWithBlankRoms(Atari800EmulatorSession session)
    {
        Atari800Profile profile = Atari800Profile.Atari800XlNtsc;
        session.ReconfigureWithRoms(profile, new byte[profile.OsRomSizeBytes], new byte[Atari800Profile.BasicRomSizeBytes]);
    }

    [Fact]
    public void TheChosenConnectionReachesTheBusBeforeAndAfterAMachineIsBuilt()
    {
        using Atari800EmulatorSession session = new();
        Assert.Equal(AtariVideoConnection.SVideo, session.VideoConnection);

        session.SetVideoConnection(AtariVideoConnection.Composite);
        ReconfigureWithBlankRoms(session);
        Assert.Equal(AtariVideoConnection.Composite, session.BusForTests.VideoConnection);

        session.SetVideoConnection(AtariVideoConnection.Rgb);
        Assert.Equal(AtariVideoConnection.Rgb, session.BusForTests.VideoConnection);
    }

    [Fact]
    public void TheViewModelOffersTheEnumValuesAndPersistsTheChoice()
    {
        using Atari800EmulatorSession session = new();
        StubUserSettingsService settings = new();
        using Atari800ViewModel vm = new(session, settings, new StubLocalizationService());

        Assert.Equal(Enum.GetNames<AtariVideoConnection>().Select(n => n.ToLowerInvariant()), vm.VideoConnectionOptions);
        Assert.Equal("svideo", vm.VideoConnection);

        Assert.True(vm.SetVideoConnection("COMPOSITE"));
        Assert.Equal(AtariVideoConnection.Composite, session.VideoConnection);
        Assert.Equal("composite", vm.VideoConnection);
        Assert.Equal("composite", settings.Current.MachineProfiles["atari800.video"]);

        Assert.False(vm.SetVideoConnection("pal"));
        Assert.Equal("composite", vm.VideoConnection);
    }

    [Fact]
    public void ASavedConnectionIsRestoredWhenTheCopyStartsAgain()
    {
        StubUserSettingsService settings = new();
        using (Atari800EmulatorSession first = new())
        using (Atari800ViewModel vm = new(first, settings, new StubLocalizationService()))
        {
            Assert.True(vm.SetVideoConnection("rgb"));
        }

        using Atari800EmulatorSession restoredSession = new();
        using Atari800ViewModel restored = new(restoredSession, settings, new StubLocalizationService());

        Assert.Equal(AtariVideoConnection.Rgb, restoredSession.VideoConnection);
        Assert.Equal("rgb", restored.VideoConnection);
    }
}
