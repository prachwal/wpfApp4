using System.Globalization;
using WpfApp4.Configuration;
using WpfApp4.Services;

namespace WpfApp4.Modules.ChipDemos.Tests;

/// <summary>Keeps the settings in memory; an update applies at once.</summary>
internal sealed class FakeUserSettings : IUserSettingsService
{
    public UserSettings Current { get; set; } = UserSettings.Default;

    public string SettingsFilePath => "memory";

    public event EventHandler<UserSettings>? SettingsChanged
    {
        add { }
        remove { }
    }

    public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

    public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
    {
        Current = settings;
        return Task.CompletedTask;
    }

    public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
    {
        Current = updater(Current);
        return Task.FromResult(Current);
    }

    public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
    {
        Current = UserSettings.Default;
        return Task.FromResult(Current);
    }
}

internal sealed class FakeLocalization : ILocalizationService
{
    public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");

    public string this[string key] => key;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }

    public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }

    public string GetString(string key) => key;

    public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";

    public string GetThemeDisplayName(AppTheme theme) => theme.ToString();

    public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
}
