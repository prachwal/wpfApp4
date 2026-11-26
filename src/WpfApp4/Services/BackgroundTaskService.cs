using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace WpfApp4.Services;

public sealed partial class BackgroundTaskService : ObservableObject, IBackgroundTaskService, IDisposable
{
    private readonly INotificationService _notificationService;
    private readonly ILocalizationService _localizationService;
    private readonly ILogger<BackgroundTaskService> _logger;
    private readonly Action<Action> _dispatch;
    private readonly SemaphoreSlim _executionGate = new(1, 1);
    private readonly Lock _ctsLock = new();
    private CancellationTokenSource? _activeCts;
    private bool _disposed;

    [ActivatorUtilitiesConstructor]
    public BackgroundTaskService(
        INotificationService notificationService,
        ILocalizationService localizationService,
        ILogger<BackgroundTaskService> logger)
        : this(notificationService, localizationService, logger, DispatchToWpfOrInline)
    {
    }

    public BackgroundTaskService(
        INotificationService notificationService,
        ILocalizationService localizationService,
        ILogger<BackgroundTaskService> logger,
        Action<Action>? dispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(logger);

        _notificationService = notificationService;
        _localizationService = localizationService;
        _logger = logger;
        _dispatch = dispatcher ?? DispatchToWpfOrInline;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string? CurrentMessage { get; private set; }

    [ObservableProperty]
    public partial double ProgressPercent { get; private set; }

    [ObservableProperty]
    public partial bool IsIndeterminate { get; private set; }

    IRelayCommand IBackgroundTaskService.CancelCommand => CancelCommand;

    public Task RunAsync(
        Func<IProgress<TaskProgress>, CancellationToken, Task> work,
        string? initialMessage = null,
        bool isIndeterminate = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        return RunAsync<object?>(
            async (progress, ct) =>
            {
                await work(progress, ct).ConfigureAwait(false);
                return null;
            },
            initialMessage,
            isIndeterminate,
            cancellationToken);
    }

    public async Task<TResult?> RunAsync<TResult>(
        Func<IProgress<TaskProgress>, CancellationToken, Task<TResult>> work,
        string? initialMessage = null,
        bool isIndeterminate = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _executionGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_ctsLock)
        {
            _activeCts = linkedCts;
        }

        string effectiveMessage = string.IsNullOrWhiteSpace(initialMessage)
            ? _localizationService.GetString("BackgroundTask_DefaultMessage")
            : initialMessage;

        _dispatch(() =>
        {
            IsBusy = true;
            CurrentMessage = effectiveMessage;
            ProgressPercent = 0;
            IsIndeterminate = isIndeterminate;
        });

        DispatchedProgress progress = new(value => _dispatch(() => ApplyProgress(value)));

        try
        {
            return await Task.Run(() => work(progress, linkedCts.Token), linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            LogBackgroundTaskCancelled(_logger);
            return default;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogBackgroundTaskFailed(_logger, ex);
            _notificationService.ShowError(
                _localizationService.GetString("BackgroundTask_ErrorTitle"),
                ex.Message);
            return default;
        }
        finally
        {
            lock (_ctsLock)
            {
                _activeCts = null;
            }

            _dispatch(() =>
            {
                IsBusy = false;
                CurrentMessage = null;
                ProgressPercent = 0;
                IsIndeterminate = false;
            });

            _executionGate.Release();
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        CancellationTokenSource? cts;
        lock (_ctsLock)
        {
            cts = _activeCts;
        }

        cts?.Cancel();
    }

    private bool CanCancel() => IsBusy;

    private void ApplyProgress(TaskProgress progress)
    {
        if (progress.Message is not null)
        {
            CurrentMessage = progress.Message;
        }

        IsIndeterminate = progress.IsIndeterminate;

        if (progress.Percentage is double percent)
        {
            ProgressPercent = Math.Clamp(percent, 0, 100);
            if (!progress.IsIndeterminate)
            {
                IsIndeterminate = false;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        CancellationTokenSource? cts;
        lock (_ctsLock)
        {
            cts = _activeCts;
            _activeCts = null;
        }

        cts?.Cancel();
        _executionGate.Dispose();
    }

    private static void DispatchToWpfOrInline(Action action)
    {
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(action);
        }
        else
        {
            action();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Background task was cancelled.")]
    private static partial void LogBackgroundTaskCancelled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Background task failed with an unhandled exception.")]
    private static partial void LogBackgroundTaskFailed(ILogger logger, Exception exception);

    private sealed class DispatchedProgress(Action<TaskProgress> handler) : IProgress<TaskProgress>
    {
        public void Report(TaskProgress value)
        {
            ArgumentNullException.ThrowIfNull(value);
            handler(value);
        }
    }
}
