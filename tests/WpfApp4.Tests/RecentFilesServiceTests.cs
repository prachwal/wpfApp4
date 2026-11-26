using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Tests;

public sealed class RecentFilesServiceTests
{
    private sealed class InMemoryUserSettingsService(UserSettings? initial = null) : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = initial ?? new UserSettings();

        public string SettingsFilePath => @"C:\Temp\WpfApp4\settings.json";

        public event EventHandler<UserSettings>? SettingsChanged;

        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current);

        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }

        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            UserSettings next = updater(Current);
            if (ReferenceEquals(next, Current))
            {
                return Task.FromResult(Current);
            }

            Current = next;
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            Current = new UserSettings();
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }
    }

    private sealed class AdvancingTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;

        public override DateTimeOffset GetUtcNow()
        {
            _now = _now.AddMinutes(1);
            return _now;
        }
    }

    [Fact]
    public async Task AddAsync_DeduplicatesAndRespectsMaxRecentFiles()
    {
        InMemoryUserSettingsService settingsService = new();
        IOptions<AppOptions> options = Options.Create(new AppOptions { MaxRecentFiles = 3 });
        AdvancingTimeProvider timeProvider = new(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
        RecentFilesService service = new(settingsService, options, timeProvider);

        await service.AddAsync(@"C:\docs\first.txt");
        await service.AddAsync(@"C:\docs\second.txt");
        await service.AddAsync(@"C:\docs\third.txt");
        await service.AddAsync(@"C:\docs\fourth.txt");

        Assert.Equal(3, service.RecentFiles.Count);
        Assert.Equal(@"C:\docs\fourth.txt", service.RecentFiles[0].Path);
        Assert.Equal("fourth.txt", service.RecentFiles[0].DisplayName);
        Assert.DoesNotContain(service.RecentFiles, e => e.Path == @"C:\docs\first.txt");

        // Re-adding an existing path moves it to top without creating a duplicate
        await service.AddAsync(@"C:\docs\second.txt", "Custom Second");
        Assert.Equal(3, service.RecentFiles.Count);
        Assert.Equal(@"C:\docs\second.txt", service.RecentFiles[0].Path);
        Assert.Equal("Custom Second", service.RecentFiles[0].DisplayName);
    }

    [Fact]
    public async Task SetPinnedRemoveAndClear_ManageEntriesAndPreservePinnedWhenRequested()
    {
        InMemoryUserSettingsService settingsService = new();
        IOptions<AppOptions> options = Options.Create(new AppOptions { MaxRecentFiles = 5 });
        AdvancingTimeProvider timeProvider = new(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
        RecentFilesService service = new(settingsService, options, timeProvider);

        await service.AddAsync(@"C:\docs\alpha.txt");
        await service.AddAsync(@"C:\docs\beta.txt");
        await service.AddAsync(@"C:\docs\gamma.txt");

        await service.SetPinnedAsync(@"C:\docs\alpha.txt", isPinned: true);

        Assert.True(service.RecentFiles[0].IsPinned);
        Assert.Equal(@"C:\docs\alpha.txt", service.RecentFiles[0].Path);

        await service.RemoveAsync(@"C:\docs\beta.txt");
        Assert.Equal(2, service.RecentFiles.Count);

        await service.ClearAsync(keepPinned: true);
        RecentFileEntry remaining = Assert.Single(service.RecentFiles);
        Assert.Equal(@"C:\docs\alpha.txt", remaining.Path);

        await service.ClearAsync(keepPinned: false);
        Assert.Empty(service.RecentFiles);
    }
}
