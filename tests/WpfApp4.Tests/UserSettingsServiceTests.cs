using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Tests;

public sealed class UserSettingsServiceTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly string _settingsFilePath;

    public UserSettingsServiceTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"WpfApp4Tests_{Guid.NewGuid():N}");
        _settingsFilePath = Path.Combine(_tempDirectory, "settings.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task LoadAsync_WhenFileDoesNotExist_ReturnsDefaultsUsingConfiguredTheme()
    {
        IOptions<AppOptions> options = Options.Create(new AppOptions { DefaultTheme = AppTheme.Dark });
        JsonUserSettingsService service = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);

        UserSettings? notified = null;
        service.SettingsChanged += (_, settings) => notified = settings;

        UserSettings loaded = await service.LoadAsync();

        Assert.Equal(AppTheme.Dark, loaded.Theme);
        Assert.True(loaded.ShowStatusBar);
        Assert.False(loaded.ConfirmBeforeExit);
        Assert.Equal(30, loaded.AutoSaveIntervalSeconds);
        Assert.Equal("pl-PL", loaded.Language);
        Assert.Equal(loaded, service.Current);
        Assert.Equal(loaded, notified);
    }

    [Fact]
    public async Task SaveAsyncAndLoadAsync_RoundTripsSettingsToJsonFile()
    {
        IOptions<AppOptions> options = Options.Create(new AppOptions());
        JsonUserSettingsService writerService = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);

        UserSettings expected = new()
        {
            Theme = AppTheme.Light,
            ShowStatusBar = false,
            ConfirmBeforeExit = true,
            AutoSaveIntervalSeconds = 120,
            Language = "en-US"
        };

        UserSettings? notifiedOnSave = null;
        writerService.SettingsChanged += (_, settings) => notifiedOnSave = settings;

        await writerService.SaveAsync(expected);

        Assert.True(File.Exists(_settingsFilePath));
        Assert.Equal(expected, writerService.Current);
        Assert.Equal(expected, notifiedOnSave);

        string rawJson = await File.ReadAllTextAsync(_settingsFilePath);
        Assert.Contains("\"Light\"", rawJson, StringComparison.Ordinal);

        JsonUserSettingsService readerService = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);
        UserSettings reloaded = await readerService.LoadAsync();

        Assert.Equal(expected, reloaded);
        Assert.Equal(expected, readerService.Current);
    }

    [Fact]
    public async Task LoadAsync_WhenJsonIsCorrupted_FallsBackToDefaults()
    {
        Directory.CreateDirectory(_tempDirectory);
        await File.WriteAllTextAsync(_settingsFilePath, "{ invalid json !!!");

        IOptions<AppOptions> options = Options.Create(new AppOptions { DefaultTheme = AppTheme.System });
        JsonUserSettingsService service = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);

        UserSettings loaded = await service.LoadAsync();

        Assert.Equal(UserSettings.Default, loaded);
        Assert.Equal(UserSettings.Default, service.Current);
    }

    [Fact]
    public async Task ResetToDefaultsAsync_RestoresDefaultsPersistsAndRaisesSettingsChanged()
    {
        IOptions<AppOptions> options = Options.Create(new AppOptions { DefaultTheme = AppTheme.Light });
        JsonUserSettingsService service = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);

        await service.SaveAsync(new UserSettings
        {
            Theme = AppTheme.Dark,
            ShowStatusBar = false,
            ConfirmBeforeExit = true,
            AutoSaveIntervalSeconds = 90,
            Language = "en-US"
        });

        UserSettings? notifiedOnReset = null;
        service.SettingsChanged += (_, settings) => notifiedOnReset = settings;

        UserSettings defaults = await service.ResetToDefaultsAsync();

        UserSettings expectedDefaults = UserSettings.CreateDefault(AppTheme.Light);
        Assert.Equal(expectedDefaults, defaults);
        Assert.Equal(expectedDefaults, service.Current);
        Assert.Equal(expectedDefaults, notifiedOnReset);

        JsonUserSettingsService reloadService = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);
        UserSettings persisted = await reloadService.LoadAsync();
        Assert.Equal(expectedDefaults, persisted);
    }
}
