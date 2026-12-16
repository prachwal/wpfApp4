using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;

namespace WpfApp4.Services;

public sealed partial class JsonUserSettingsService : IUserSettingsService, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AppTheme _defaultTheme;
    private readonly int _maxRecentFiles;
    private readonly ILogger<JsonUserSettingsService> _logger;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private volatile UserSettings _current;
    private bool _disposed;

    [ActivatorUtilitiesConstructor]
    public JsonUserSettingsService(
        IOptions<AppOptions> options,
        ILogger<JsonUserSettingsService> logger)
        : this(options, logger, GetDefaultSettingsFilePath())
    {
    }

    public JsonUserSettingsService(
        IOptions<AppOptions> options,
        ILogger<JsonUserSettingsService> logger,
        string settingsFilePath)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsFilePath);

        _defaultTheme = options.Value.DefaultTheme;
        _maxRecentFiles = Math.Max(1, options.Value.MaxRecentFiles);
        _logger = logger;
        SettingsFilePath = settingsFilePath;
        _current = CreateDefaultSettings();
    }

    public UserSettings Current => _current;

    public string SettingsFilePath { get; }

    public event EventHandler<UserSettings>? SettingsChanged;

    public async Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            UserSettings loaded = await LoadCoreAsync(cancellationToken).ConfigureAwait(false);
            Publish(loaded);
            return loaded;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(settings);

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            UserSettings sanitized = Sanitize(settings);
            await WriteFileAsync(sanitized, cancellationToken).ConfigureAwait(false);
            LogSettingsSaved(_logger, SettingsFilePath);
            Publish(sanitized);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(updater);

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            UserSettings current = _current;
            UserSettings next = updater(current);
            ArgumentNullException.ThrowIfNull(next);

            if (ReferenceEquals(next, current))
            {
                return current;
            }

            UserSettings sanitized = Sanitize(next);
            await WriteFileAsync(sanitized, cancellationToken).ConfigureAwait(false);
            LogSettingsSaved(_logger, SettingsFilePath);
            Publish(sanitized);
            return sanitized;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    // Raised while the lock is held so notifications arrive in write order.
    // Subscribers must not block on another save, or they will deadlock.
    private void Publish(UserSettings settings)
    {
        _current = settings;
        SettingsChanged?.Invoke(this, settings);
    }

    public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
        UpdateAsync(_ => CreateDefaultSettings(), cancellationToken);

    private async Task<UserSettings> LoadCoreAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(SettingsFilePath))
        {
            LogSettingsFileNotFound(_logger, SettingsFilePath);
            return CreateDefaultSettings();
        }

        try
        {
            FileStream stream = new(
                SettingsFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                useAsync: true);

            UserSettings? loaded;
            await using (stream.ConfigureAwait(false))
            {
                loaded = await JsonSerializer
                    .DeserializeAsync<UserSettings>(stream, SerializerOptions, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (loaded is null)
            {
                LogSettingsEmpty(_logger, SettingsFilePath);
                return CreateDefaultSettings();
            }

            UserSettings sanitized = Sanitize(loaded);
            LogSettingsLoaded(_logger, SettingsFilePath);
            return sanitized;
        }
        catch (JsonException ex)
        {
            LogSettingsLoadFailed(_logger, SettingsFilePath, ex);
            return CreateDefaultSettings();
        }
        catch (IOException ex)
        {
            LogSettingsLoadFailed(_logger, SettingsFilePath, ex);
            return CreateDefaultSettings();
        }
        catch (UnauthorizedAccessException ex)
        {
            LogSettingsLoadFailed(_logger, SettingsFilePath, ex);
            return CreateDefaultSettings();
        }
    }

    private async Task WriteFileAsync(UserSettings sanitized, CancellationToken cancellationToken)
    {
        string? directory = Path.GetDirectoryName(SettingsFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempFilePath = $"{SettingsFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            FileStream stream = new(
                tempFilePath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true);

            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer
                    .SerializeAsync(stream, sanitized, SerializerOptions, cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempFilePath, SettingsFilePath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempFilePath))
            {
                try
                {
                    File.Delete(tempFilePath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temporary file.
                }
            }

            throw;
        }
    }

    private UserSettings CreateDefaultSettings() => UserSettings.CreateDefault(_defaultTheme);

    private UserSettings Sanitize(UserSettings settings)
    {
        int clampedInterval = Math.Clamp(
            settings.AutoSaveIntervalSeconds,
            UserSettings.MinAutoSaveSeconds,
            UserSettings.MaxAutoSaveSeconds);

        string language = string.IsNullOrWhiteSpace(settings.Language)
            ? UserSettings.Default.Language
            : settings.Language;

        AppTheme theme = Enum.IsDefined(settings.Theme)
            ? settings.Theme
            : UserSettings.Default.Theme;

        WindowPlacementSettings? windowPlacement = SanitizeWindowPlacement(settings.WindowPlacement);
        List<RecentFileEntry> recentFiles = SanitizeRecentFiles(settings.RecentFiles, _maxRecentFiles);
        Dictionary<string, MachineFirmwareSetting> machineFirmwares = settings.MachineFirmwares is null
            ? new(StringComparer.OrdinalIgnoreCase)
            : new(settings.MachineFirmwares, StringComparer.OrdinalIgnoreCase);

        return settings with
        {
            Theme = theme,
            AutoSaveIntervalSeconds = clampedInterval,
            Language = language,
            WindowPlacement = windowPlacement,
            RecentFiles = recentFiles,
            MachineFirmwares = machineFirmwares
        };
    }

    private static List<RecentFileEntry> SanitizeRecentFiles(List<RecentFileEntry>? entries, int maxRecentFiles)
    {
        if (entries is null || entries.Count == 0)
        {
            return [];
        }

        List<RecentFileEntry> sanitized = [];
        HashSet<string> seenPaths = new(StringComparer.OrdinalIgnoreCase);

        foreach (RecentFileEntry? entry in entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Path))
            {
                continue;
            }

            string trimmedPath = entry.Path.Trim();
            if (!seenPaths.Add(trimmedPath))
            {
                continue;
            }

            string displayName = string.IsNullOrWhiteSpace(entry.DisplayName)
                ? Path.GetFileName(trimmedPath)
                : entry.DisplayName.Trim();

            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = trimmedPath;
            }

            sanitized.Add(entry with
            {
                Path = trimmedPath,
                DisplayName = displayName
            });

            if (sanitized.Count >= maxRecentFiles)
            {
                break;
            }
        }

        return sanitized;
    }

    private static WindowPlacementSettings? SanitizeWindowPlacement(WindowPlacementSettings? placement)
    {
        if (placement is null)
        {
            return null;
        }

        if (!double.IsFinite(placement.Width)
            || !double.IsFinite(placement.Height)
            || !double.IsFinite(placement.Left)
            || !double.IsFinite(placement.Top)
            || placement.Width <= 0
            || placement.Height <= 0)
        {
            return null;
        }

        return placement with
        {
            Width = Math.Max(placement.Width, WindowPlacementSettings.MinWidth),
            Height = Math.Max(placement.Height, WindowPlacementSettings.MinHeight)
        };
    }

    private static string GetDefaultSettingsFilePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "WpfApp4", "settings.json");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _syncLock.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Settings file not found at '{Path}'. Using defaults.")]
    private static partial void LogSettingsFileNotFound(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Settings file at '{Path}' was empty. Using defaults.")]
    private static partial void LogSettingsEmpty(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Loaded user settings from '{Path}'.")]
    private static partial void LogSettingsLoaded(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to load user settings from '{Path}'. Falling back to defaults.")]
    private static partial void LogSettingsLoadFailed(ILogger logger, string path, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Saved user settings to '{Path}'.")]
    private static partial void LogSettingsSaved(ILogger logger, string path);
}
