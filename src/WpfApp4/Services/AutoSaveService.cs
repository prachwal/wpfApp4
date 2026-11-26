using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WpfApp4.Configuration;

namespace WpfApp4.Services;

public sealed partial class AutoSaveService : IAutoSaveService, IHostedService
{
    private readonly IUserSettingsService _userSettingsService;
    private readonly IReadOnlyList<IAutoSaveParticipant> _participants;
    private readonly ILogger<AutoSaveService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _stateLock = new();

    private PeriodicTimer? _timer;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private bool _disposed;

    public AutoSaveService(
        IUserSettingsService userSettingsService,
        IEnumerable<IAutoSaveParticipant> participants,
        ILogger<AutoSaveService> logger)
        : this(userSettingsService, participants, logger, TimeProvider.System)
    {
    }

    [ActivatorUtilitiesConstructor]
    public AutoSaveService(
        IUserSettingsService userSettingsService,
        IEnumerable<IAutoSaveParticipant> participants,
        ILogger<AutoSaveService> logger,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(participants);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _userSettingsService = userSettingsService;
        _participants = [.. participants];
        _logger = logger;
        _timeProvider = timeProvider;

        Interval = ResolveInterval(_userSettingsService.Current);
        _userSettingsService.SettingsChanged += OnSettingsChanged;
    }

    public TimeSpan Interval { get; private set; }

    public bool IsRunning { get; private set; }

    public void Start()
    {
        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (IsRunning)
            {
                return;
            }

            _loopCts = new CancellationTokenSource();
            _timer = new PeriodicTimer(Interval, _timeProvider);
            IsRunning = true;
            _loopTask = RunLoopAsync(_timer, _loopCts.Token);
        }

        LogAutoSaveStarted(_logger, Interval.TotalSeconds);
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        PeriodicTimer? timer;
        Task? loopTask;

        lock (_stateLock)
        {
            if (!IsRunning)
            {
                return;
            }

            IsRunning = false;
            cts = _loopCts;
            timer = _timer;
            loopTask = _loopTask;
            _loopCts = null;
            _timer = null;
            _loopTask = null;
        }

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            cts.Dispose();
        }

        timer?.Dispose();

        if (loopTask is not null)
        {
            try
            {
                await loopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown.
            }
        }

        LogAutoSaveStopped(_logger);
    }

    public async Task TriggerSaveAsync(CancellationToken cancellationToken = default)
    {
        foreach (IAutoSaveParticipant participant in _participants)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!participant.HasPendingChanges)
            {
                continue;
            }

            try
            {
                await participant.AutoSaveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                LogParticipantAutoSaveFailed(_logger, participant.GetType().Name, ex);
            }
        }
    }

    Task IHostedService.StartAsync(CancellationToken cancellationToken)
    {
        Start();
        return Task.CompletedTask;
    }

    async Task IHostedService.StopAsync(CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        PeriodicTimer? timer;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            IsRunning = false;
            cts = _loopCts;
            timer = _timer;
            _loopCts = null;
            _timer = null;
            _loopTask = null;
        }

        _userSettingsService.SettingsChanged -= OnSettingsChanged;
        cts?.Cancel();
        cts?.Dispose();
        timer?.Dispose();
    }

    private async Task RunLoopAsync(PeriodicTimer timer, CancellationToken cancellationToken)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await TriggerSaveAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when StopAsync or Dispose cancels the loop.
        }
    }

    private void OnSettingsChanged(object? sender, UserSettings settings)
    {
        TimeSpan updatedInterval = ResolveInterval(settings);

        lock (_stateLock)
        {
            if (_disposed || updatedInterval == Interval)
            {
                return;
            }

            Interval = updatedInterval;
            if (_timer is not null)
            {
                _timer.Period = updatedInterval;
            }
        }

        LogIntervalUpdated(_logger, updatedInterval.TotalSeconds);
    }

    private static TimeSpan ResolveInterval(UserSettings settings)
    {
        int seconds = Math.Clamp(
            settings.AutoSaveIntervalSeconds,
            UserSettings.MinAutoSaveSeconds,
            UserSettings.MaxAutoSaveSeconds);
        return TimeSpan.FromSeconds(seconds);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Auto-save service started with interval {IntervalSeconds}s.")]
    private static partial void LogAutoSaveStarted(ILogger logger, double intervalSeconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Auto-save service stopped.")]
    private static partial void LogAutoSaveStopped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Auto-save interval updated to {IntervalSeconds}s.")]
    private static partial void LogIntervalUpdated(ILogger logger, double intervalSeconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "Auto-save failed for participant '{ParticipantName}'.")]
    private static partial void LogParticipantAutoSaveFailed(ILogger logger, string participantName, Exception exception);
}
