using WpfApp4.Configuration;

namespace WpfApp4.Services;

public interface IRecentFilesService
{
    IReadOnlyList<RecentFileEntry> RecentFiles { get; }

    event EventHandler<IReadOnlyList<RecentFileEntry>>? RecentFilesChanged;

    Task AddAsync(string path, string? displayName = null, CancellationToken cancellationToken = default);

    Task SetPinnedAsync(string path, bool isPinned, CancellationToken cancellationToken = default);

    Task RemoveAsync(string path, CancellationToken cancellationToken = default);

    Task ClearAsync(bool keepPinned = true, CancellationToken cancellationToken = default);
}
