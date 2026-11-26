using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Configuration;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Tests;

public sealed class AutoSaveServiceTests
{
    private sealed class InMemorySettingsService(UserSettings? initial = null) : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = initial ?? UserSettings.Default;

        public string SettingsFilePath => "settings.json";

        public event EventHandler<UserSettings>? SettingsChanged;

        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current);

        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            SettingsChanged?.Invoke(this, settings);
            return Task.CompletedTask;
        }

        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current);
    }

    private sealed class StubParticipant(bool hasPendingChanges, bool throwOnSave = false) : IAutoSaveParticipant
    {
        private readonly TaskCompletionSource _savedSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool HasPendingChanges { get; set; } = hasPendingChanges;

        public int SaveCount { get; private set; }

        public Task SavedTask => _savedSignal.Task;

        public Task AutoSaveAsync(CancellationToken cancellationToken = default)
        {
            if (throwOnSave)
            {
                throw new InvalidOperationException("Simulated auto-save failure.");
            }

            SaveCount++;
            HasPendingChanges = false;
            _savedSignal.TrySetResult();
            return Task.CompletedTask;
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly List<ManualTimer> _timers = [];

        public TimeSpan? LastPeriod { get; private set; }

        public void FireAllTimers()
        {
            foreach (ManualTimer timer in _timers.ToArray())
            {
                timer.Fire();
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            LastPeriod = period;
            ManualTimer timer = new(this, callback, state);
            _timers.Add(timer);
            return timer;
        }

        internal void Remove(ManualTimer timer) => _timers.Remove(timer);

        internal sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                owner.LastPeriod = period;
                return true;
            }

            public void Fire() => callback(state);

            public void Dispose() => owner.Remove(this);

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    [Fact]
    public async Task TriggerSaveAsync_SavesOnlyParticipantsWithPendingChangesAndIsolatesFailures()
    {
        InMemorySettingsService settingsService = new();
        StubParticipant cleanParticipant = new(hasPendingChanges: false);
        StubParticipant failingParticipant = new(hasPendingChanges: true, throwOnSave: true);
        StubParticipant dirtyParticipant = new(hasPendingChanges: true);

        using AutoSaveService service = new(
            settingsService,
            [cleanParticipant, failingParticipant, dirtyParticipant],
            NullLogger<AutoSaveService>.Instance);

        await service.TriggerSaveAsync();

        Assert.Equal(0, cleanParticipant.SaveCount);
        Assert.Equal(1, dirtyParticipant.SaveCount);
        Assert.False(dirtyParticipant.HasPendingChanges);
    }

    [Fact]
    public async Task SettingsChanged_UpdatesIntervalAndTimerPeriod()
    {
        InMemorySettingsService settingsService = new(new UserSettings { AutoSaveIntervalSeconds = 15 });
        ManualTimeProvider timeProvider = new();

        using AutoSaveService service = new(
            settingsService,
            [],
            NullLogger<AutoSaveService>.Instance,
            timeProvider);

        Assert.Equal(TimeSpan.FromSeconds(15), service.Interval);

        service.Start();
        Assert.True(service.IsRunning);

        await settingsService.SaveAsync(settingsService.Current with { AutoSaveIntervalSeconds = 90 });

        Assert.Equal(TimeSpan.FromSeconds(90), service.Interval);
        Assert.Equal(TimeSpan.FromSeconds(90), timeProvider.LastPeriod);

        await service.StopAsync();
        Assert.False(service.IsRunning);
    }

    [Fact]
    public async Task Start_TriggersParticipantOnPeriodicTimerTick()
    {
        InMemorySettingsService settingsService = new(new UserSettings { AutoSaveIntervalSeconds = 10 });
        ManualTimeProvider timeProvider = new();
        StubParticipant participant = new(hasPendingChanges: true);

        using AutoSaveService service = new(
            settingsService,
            [participant],
            NullLogger<AutoSaveService>.Instance,
            timeProvider);

        service.Start();
        timeProvider.FireAllTimers();

        await participant.SavedTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, participant.SaveCount);

        await service.StopAsync();
    }

    [Fact]
    public async Task WorkspaceViewModel_ImplementsIAutoSaveParticipant()
    {
        LocalizationService localizationService = new();
        WorkspaceViewModel vm = new(localizationService, NullLogger<WorkspaceViewModel>.Instance);

        Assert.False(vm.HasPendingChanges);

        vm.NewItemTitle = "Auto-saved task";
        vm.AddItemCommand.Execute(null);
        Assert.True(vm.HasPendingChanges);

        await vm.AutoSaveAsync();
        Assert.False(vm.HasPendingChanges);
        Assert.NotNull(vm.LastAutoSavedAt);

        vm.Items[0].IsCompleted = !vm.Items[0].IsCompleted;
        Assert.True(vm.HasPendingChanges);
    }
}
