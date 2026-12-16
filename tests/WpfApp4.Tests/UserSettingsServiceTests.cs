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
    public async Task SaveAsyncAndLoadAsync_PersistsFirmwarePathsPerMachineCopy()
    {
        IOptions<AppOptions> options = Options.Create(new AppOptions());
        using JsonUserSettingsService writer = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);
        UserSettings expected = new()
        {
            MachineFirmwares = new(StringComparer.OrdinalIgnoreCase)
            {
                ["apple2"] = new(ExtensionRomPath: @"C:\Users\przem\Downloads\aid.rom",
                    SuperSerialRomPath: @"C:\Users\przem\Downloads\ssc.rom"),
                ["apple2-2"] = new(Page0Path: @"C:\Users\przem\Downloads\e000.rom", UseDiagnosticFirmware: false,
                    SilentypeRomPath: @"C:\Users\przem\Downloads\silentype.rom")
            }
        };

        await writer.SaveAsync(expected);
        using JsonUserSettingsService reader = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);
        UserSettings loaded = await reader.LoadAsync();

        Assert.Equal(expected, loaded);
        Assert.Equal(@"C:\Users\przem\Downloads\aid.rom", loaded.MachineFirmwares["apple2"].ExtensionRomPath);
        Assert.Equal(@"C:\Users\przem\Downloads\e000.rom", loaded.MachineFirmwares["apple2-2"].Page0Path);
        Assert.Equal(@"C:\Users\przem\Downloads\ssc.rom", loaded.MachineFirmwares["apple2"].SuperSerialRomPath);
        Assert.Equal(@"C:\Users\przem\Downloads\silentype.rom", loaded.MachineFirmwares["apple2-2"].SilentypeRomPath);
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

    [Fact]
    public async Task SaveAsync_OverwritesAtomicallyAndLeavesNoTempFiles()
    {
        IOptions<AppOptions> options = Options.Create(new AppOptions());
        JsonUserSettingsService service = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);

        await service.SaveAsync(new UserSettings { Theme = AppTheme.Light, AutoSaveIntervalSeconds = 20 });
        await service.SaveAsync(new UserSettings { Theme = AppTheme.Dark, AutoSaveIntervalSeconds = 45, IsNavigationPaneOpen = false });

        string[] tempFiles = Directory.GetFiles(_tempDirectory, "*.tmp");
        Assert.Empty(tempFiles);

        JsonUserSettingsService reloadService = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);
        UserSettings loaded = await reloadService.LoadAsync();
        Assert.Equal(AppTheme.Dark, loaded.Theme);
        Assert.Equal(45, loaded.AutoSaveIntervalSeconds);
        Assert.False(loaded.IsNavigationPaneOpen);
    }

    [Fact]
    public async Task SaveAsyncAndLoadAsync_RoundTripsWindowPlacementIncludingMultiMonitorNegativeCoords()
    {
        IOptions<AppOptions> options = Options.Create(new AppOptions());
        JsonUserSettingsService service = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);

        WindowPlacementSettings placement = new()
        {
            Left = -1200,
            Top = 120,
            Width = 1280,
            Height = 720,
            IsMaximized = true
        };

        await service.SaveAsync(new UserSettings
        {
            WindowPlacement = placement,
            IsNavigationPaneOpen = false
        });

        JsonUserSettingsService reloadService = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);
        UserSettings loaded = await reloadService.LoadAsync();

        Assert.Equal(placement, loaded.WindowPlacement);
        Assert.False(loaded.IsNavigationPaneOpen);
    }

    [Fact]
    public async Task LoadAsync_SanitizesWindowPlacementDimensions()
    {
        Directory.CreateDirectory(_tempDirectory);
        IOptions<AppOptions> options = Options.Create(new AppOptions());
        JsonUserSettingsService service = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);

        // Too small positive dimensions should clamp up to minimums
        await File.WriteAllTextAsync(
            _settingsFilePath,
            """
            {
              "WindowPlacement": {
                "Width": 150,
                "Height": 100,
                "Left": 50,
                "Top": 60,
                "IsMaximized": false
              }
            }
            """);

        UserSettings clamped = await service.LoadAsync();
        Assert.NotNull(clamped.WindowPlacement);
        Assert.Equal(WindowPlacementSettings.MinWidth, clamped.WindowPlacement.Width);
        Assert.Equal(WindowPlacementSettings.MinHeight, clamped.WindowPlacement.Height);
        Assert.Equal(50, clamped.WindowPlacement.Left);
        Assert.Equal(60, clamped.WindowPlacement.Top);

        // Non-positive dimensions should discard placement as null
        await File.WriteAllTextAsync(
            _settingsFilePath,
            """
            {
              "WindowPlacement": {
                "Width": 0,
                "Height": -200,
                "Left": 50,
                "Top": 60,
                "IsMaximized": false
              }
            }
            """);

        UserSettings discarded = await service.LoadAsync();
        Assert.Null(discarded.WindowPlacement);
    }

    [Fact]
    public async Task SaveAsyncAndLoadAsync_RoundTripsMinimizeToTrayAndSanitizesRecentFiles()
    {
        IOptions<AppOptions> options = Options.Create(new AppOptions { MaxRecentFiles = 2 });
        JsonUserSettingsService service = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);

        UserSettings input = new()
        {
            MinimizeToTray = true,
            RecentFiles =
            [
                new RecentFileEntry { Path = @"C:\Work\one.txt", DisplayName = "", LastOpenedUtc = DateTimeOffset.UtcNow, IsPinned = true },
                new RecentFileEntry { Path = @"C:\Work\one.txt", DisplayName = "Duplicate", LastOpenedUtc = DateTimeOffset.UtcNow },
                new RecentFileEntry { Path = "   ", DisplayName = "Invalid" },
                new RecentFileEntry { Path = @"C:\Work\two.txt", DisplayName = "Two", LastOpenedUtc = DateTimeOffset.UtcNow },
                new RecentFileEntry { Path = @"C:\Work\three.txt", DisplayName = "Three", LastOpenedUtc = DateTimeOffset.UtcNow }
            ]
        };

        await service.SaveAsync(input);

        JsonUserSettingsService reloadService = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);
        UserSettings loaded = await reloadService.LoadAsync();

        Assert.True(loaded.MinimizeToTray);
        Assert.Equal(2, loaded.RecentFiles.Count);
        Assert.Equal(@"C:\Work\one.txt", loaded.RecentFiles[0].Path);
        Assert.Equal("one.txt", loaded.RecentFiles[0].DisplayName);
        Assert.True(loaded.RecentFiles[0].IsPinned);
        Assert.Equal(@"C:\Work\two.txt", loaded.RecentFiles[1].Path);
    }

    [Fact]
    public async Task UpdateAsync_WhenCalledConcurrently_PreservesAllUpdatesWithoutOverwrites()
    {
        const int updateCount = 12;
        IOptions<AppOptions> options = Options.Create(new AppOptions { MaxRecentFiles = updateCount });
        using JsonUserSettingsService service = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);

        Task[] tasks =
        [
            service.UpdateAsync(s => s with { ShowStatusBar = false }),
            service.UpdateAsync(s => s with { ConfirmBeforeExit = true }),
            service.UpdateAsync(s => s with { MinimizeToTray = true }),
            service.UpdateAsync(s => s with { IsNavigationPaneOpen = false }),
            .. Enumerable.Range(0, updateCount).Select(i => service.UpdateAsync(s => s with
            {
                RecentFiles =
                [
                    .. s.RecentFiles,
                    new RecentFileEntry
                    {
                        Path = $@"C:\Work\file_{i}.txt",
                        DisplayName = $"file_{i}.txt",
                        LastOpenedUtc = DateTimeOffset.UtcNow
                    }
                ]
            }))
        ];

        await Task.WhenAll(tasks);

        Assert.False(service.Current.ShowStatusBar);
        Assert.True(service.Current.ConfirmBeforeExit);
        Assert.True(service.Current.MinimizeToTray);
        Assert.False(service.Current.IsNavigationPaneOpen);
        Assert.Equal(updateCount, service.Current.RecentFiles.Count);

        using JsonUserSettingsService reloadService = new(options, NullLogger<JsonUserSettingsService>.Instance, _settingsFilePath);
        UserSettings persisted = await reloadService.LoadAsync();
        Assert.False(persisted.ShowStatusBar);
        Assert.True(persisted.ConfirmBeforeExit);
        Assert.True(persisted.MinimizeToTray);
        Assert.False(persisted.IsNavigationPaneOpen);
        Assert.Equal(updateCount, persisted.RecentFiles.Count);
    }
}
