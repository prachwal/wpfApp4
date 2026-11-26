using WpfApp4.Configuration;

namespace WpfApp4.Services;

public interface IUserSettingsService
{
    UserSettings Current { get; }

    string SettingsFilePath { get; }

    event EventHandler<UserSettings>? SettingsChanged;

    Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default);

    Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default);

    Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default);
}
