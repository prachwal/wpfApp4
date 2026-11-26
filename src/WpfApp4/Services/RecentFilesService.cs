using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;

namespace WpfApp4.Services;

public sealed class RecentFilesService : IRecentFilesService
{
    private readonly IUserSettingsService _userSettingsService;
    private readonly int _maxRecentFiles;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public RecentFilesService(
        IUserSettingsService userSettingsService,
        IOptions<AppOptions> options)
        : this(userSettingsService, options, TimeProvider.System)
    {
    }

    public RecentFilesService(
        IUserSettingsService userSettingsService,
        IOptions<AppOptions> options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _userSettingsService = userSettingsService;
        _maxRecentFiles = Math.Max(1, options.Value.MaxRecentFiles);
        _timeProvider = timeProvider;

        _userSettingsService.SettingsChanged += (_, settings) =>
            RecentFilesChanged?.Invoke(this, settings.RecentFiles.AsReadOnly());
    }

    public IReadOnlyList<RecentFileEntry> RecentFiles => _userSettingsService.Current.RecentFiles.AsReadOnly();

    public event EventHandler<IReadOnlyList<RecentFileEntry>>? RecentFilesChanged;

    public async Task AddAsync(string path, string? displayName = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string normalizedPath = NormalizePath(path);
        string resolvedDisplayName = ResolveDisplayName(normalizedPath, displayName);

        List<RecentFileEntry> updatedList = [.. _userSettingsService.Current.RecentFiles];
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
            LastOpenedUtc = _timeProvider.GetUtcNow(),
            IsPinned = existing?.IsPinned ?? false
        };

        updatedList.Add(newEntry);

        List<RecentFileEntry> normalized = NormalizeAndBound(updatedList, _maxRecentFiles);
        await SaveRecentFilesAsync(normalized, cancellationToken).ConfigureAwait(false);
    }

    public async Task SetPinnedAsync(string path, bool isPinned, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string normalizedPath = NormalizePath(path);
        List<RecentFileEntry> updatedList = [.. _userSettingsService.Current.RecentFiles];
        int index = updatedList.FindIndex(
            entry => string.Equals(entry.Path, normalizedPath, StringComparison.OrdinalIgnoreCase));

        if (index < 0 || updatedList[index].IsPinned == isPinned)
        {
            return;
        }

        updatedList[index] = updatedList[index] with { IsPinned = isPinned };
        List<RecentFileEntry> normalized = NormalizeAndBound(updatedList, _maxRecentFiles);
        await SaveRecentFilesAsync(normalized, cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string normalizedPath = NormalizePath(path);
        List<RecentFileEntry> updatedList = _userSettingsService.Current.RecentFiles
            .Where(entry => !string.Equals(entry.Path, normalizedPath, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (updatedList.Count == _userSettingsService.Current.RecentFiles.Count)
        {
            return;
        }

        await SaveRecentFilesAsync(updatedList, cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearAsync(bool keepPinned = true, CancellationToken cancellationToken = default)
    {
        List<RecentFileEntry> updatedList = keepPinned
            ? _userSettingsService.Current.RecentFiles.Where(entry => entry.IsPinned).ToList()
            : [];

        if (updatedList.Count == _userSettingsService.Current.RecentFiles.Count)
        {
            return;
        }

        await SaveRecentFilesAsync(updatedList, cancellationToken).ConfigureAwait(false);
    }

    private Task SaveRecentFilesAsync(List<RecentFileEntry> entries, CancellationToken cancellationToken)
    {
        UserSettings updated = _userSettingsService.Current with
        {
            RecentFiles = entries
        };

        return _userSettingsService.SaveAsync(updated, cancellationToken);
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
}
