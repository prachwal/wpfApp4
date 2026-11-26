using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;

namespace WpfApp4.Services;

public sealed partial class RecentFilesService : IRecentFilesService
{
    private readonly IUserSettingsService _userSettingsService;
    private readonly int _maxRecentFiles;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RecentFilesService> _logger;

    [ActivatorUtilitiesConstructor]
    public RecentFilesService(
        IUserSettingsService userSettingsService,
        IOptions<AppOptions> options,
        TimeProvider timeProvider,
        ILogger<RecentFilesService> logger)
    {
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _userSettingsService = userSettingsService;
        _maxRecentFiles = Math.Max(1, options.Value.MaxRecentFiles);
        _timeProvider = timeProvider;
        _logger = logger;

        _userSettingsService.SettingsChanged += (_, settings) =>
            RecentFilesChanged?.Invoke(this, settings.RecentFiles.AsReadOnly());
    }

    public RecentFilesService(
        IUserSettingsService userSettingsService,
        IOptions<AppOptions> options,
        TimeProvider? timeProvider = null)
        : this(userSettingsService, options, timeProvider ?? TimeProvider.System, NullLogger<RecentFilesService>.Instance)
    {
    }

    public IReadOnlyList<RecentFileEntry> RecentFiles => _userSettingsService.Current.RecentFiles.AsReadOnly();

    public event EventHandler<IReadOnlyList<RecentFileEntry>>? RecentFilesChanged;

    public async Task AddAsync(string path, string? displayName = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string normalizedPath = NormalizePath(path);
        string resolvedDisplayName = ResolveDisplayName(normalizedPath, displayName);
        DateTimeOffset openedUtc = _timeProvider.GetUtcNow();

        UserSettings updated = await _userSettingsService.UpdateAsync(current =>
        {
            List<RecentFileEntry> updatedList = [.. current.RecentFiles];
            RecentFileEntry? existing = updatedList.FirstOrDefault(
                entry => string.Equals(entry.Path, normalizedPath, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                updatedList.Remove(existing);
            }

            RecentFileEntry newEntry = new()
            {
                Path = normalizedPath,
                DisplayName = resolvedDisplayName,
                LastOpenedUtc = openedUtc,
                IsPinned = existing?.IsPinned ?? false
            };

            updatedList.Add(newEntry);
            return current with { RecentFiles = NormalizeAndBound(updatedList, _maxRecentFiles) };
        }, cancellationToken).ConfigureAwait(false);

        LogRecentFileAdded(_logger, normalizedPath, updated.RecentFiles.Count);
    }

    public async Task SetPinnedAsync(string path, bool isPinned, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string normalizedPath = NormalizePath(path);
        bool changed = false;

        await _userSettingsService.UpdateAsync(current =>
        {
            List<RecentFileEntry> updatedList = [.. current.RecentFiles];
            int index = updatedList.FindIndex(
                entry => string.Equals(entry.Path, normalizedPath, StringComparison.OrdinalIgnoreCase));

            if (index < 0 || updatedList[index].IsPinned == isPinned)
            {
                changed = false;
                return current;
            }

            updatedList[index] = updatedList[index] with { IsPinned = isPinned };
            changed = true;
            return current with { RecentFiles = NormalizeAndBound(updatedList, _maxRecentFiles) };
        }, cancellationToken).ConfigureAwait(false);

        if (changed)
        {
            LogRecentFilePinChanged(_logger, normalizedPath, isPinned);
        }
    }

    public async Task RemoveAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string normalizedPath = NormalizePath(path);
        bool changed = false;

        await _userSettingsService.UpdateAsync(current =>
        {
            List<RecentFileEntry> updatedList = current.RecentFiles
                .Where(entry => !string.Equals(entry.Path, normalizedPath, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (updatedList.Count == current.RecentFiles.Count)
            {
                changed = false;
                return current;
            }

            changed = true;
            return current with { RecentFiles = updatedList };
        }, cancellationToken).ConfigureAwait(false);

        if (changed)
        {
            LogRecentFileRemoved(_logger, normalizedPath);
        }
    }

    public async Task ClearAsync(bool keepPinned = true, CancellationToken cancellationToken = default)
    {
        bool changed = false;

        await _userSettingsService.UpdateAsync(current =>
        {
            List<RecentFileEntry> updatedList = keepPinned
                ? current.RecentFiles.Where(entry => entry.IsPinned).ToList()
                : [];

            if (updatedList.Count == current.RecentFiles.Count)
            {
                changed = false;
                return current;
            }

            changed = true;
            return current with { RecentFiles = updatedList };
        }, cancellationToken).ConfigureAwait(false);

        if (changed)
        {
            LogRecentFilesCleared(_logger, keepPinned);
        }
    }

    private static List<RecentFileEntry> NormalizeAndBound(IEnumerable<RecentFileEntry> entries, int maxRecentFiles)
    {
        return entries
            .OrderByDescending(entry => entry.IsPinned)
            .ThenByDescending(entry => entry.LastOpenedUtc)
            .Take(maxRecentFiles)
            .ToList();
    }

    private static string NormalizePath(string path)
    {
        string trimmed = path.Trim();
        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return trimmed;
        }
    }

    private static string ResolveDisplayName(string normalizedPath, string? displayName)
    {
        if (!string.IsNullOrWhiteSpace(displayName))
        {
            return displayName.Trim();
        }

        string fileName = Path.GetFileName(normalizedPath);
        return string.IsNullOrWhiteSpace(fileName) ? normalizedPath : fileName;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Added recent file '{Path}' (Total={Count}).")]
    private static partial void LogRecentFileAdded(ILogger logger, string path, int count);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Updated pin state for recent file '{Path}' to {IsPinned}.")]
    private static partial void LogRecentFilePinChanged(ILogger logger, string path, bool isPinned);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Removed recent file '{Path}'.")]
    private static partial void LogRecentFileRemoved(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Cleared recent files (KeepPinned={KeepPinned}).")]
    private static partial void LogRecentFilesCleared(ILogger logger, bool keepPinned);
}
