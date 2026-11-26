using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace WpfApp4.Services;

public sealed partial class NotificationService : INotificationService, IDisposable
{
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(5);
    public const int MaxVisibleNotifications = 5;

    private readonly ILogger<NotificationService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Action<Action> _dispatch;
    private readonly ObservableCollection<NotificationMessage> _notifications = [];
    private readonly Dictionary<Guid, ITimer> _timers = [];
    private readonly Lock _timersLock = new();
    private bool _disposed;

    [ActivatorUtilitiesConstructor]
    public NotificationService(ILogger<NotificationService> logger)
        : this(logger, TimeProvider.System, DispatchToWpfOrInline)
    {
    }

    public NotificationService(
        ILogger<NotificationService> logger,
        TimeProvider timeProvider,
        Action<Action>? dispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _logger = logger;
        _timeProvider = timeProvider;
        _dispatch = dispatcher ?? DispatchToWpfOrInline;
        Notifications = new ReadOnlyObservableCollection<NotificationMessage>(_notifications);
    }

    public ReadOnlyObservableCollection<NotificationMessage> Notifications { get; }

    public NotificationMessage Show(NotificationMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        lock (_timersLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        _dispatch(() =>
        {
            while (_notifications.Count >= MaxVisibleNotifications)
            {
                NotificationMessage oldest = _notifications[0];
                _notifications.RemoveAt(0);
                DisposeTimer(oldest.Id);
            }

            _notifications.Add(message);
        });

        ScheduleAutoDismiss(message);
        LogNotificationShown(_logger, message.Severity, message.Title);
        return message;
    }

    public NotificationMessage ShowInfo(
        string title,
        string message,
        string? actionLabel = null,
        Action? actionCallback = null,
        TimeSpan? duration = null) =>
        Show(CreateMessage(title, message, NotificationSeverity.Info, actionLabel, actionCallback, duration));

    public NotificationMessage ShowSuccess(
        string title,
        string message,
        string? actionLabel = null,
        Action? actionCallback = null,
        TimeSpan? duration = null) =>
        Show(CreateMessage(title, message, NotificationSeverity.Success, actionLabel, actionCallback, duration));

    public NotificationMessage ShowWarning(
        string title,
        string message,
        string? actionLabel = null,
        Action? actionCallback = null,
        TimeSpan? duration = null) =>
        Show(CreateMessage(title, message, NotificationSeverity.Warning, actionLabel, actionCallback, duration));

    public NotificationMessage ShowError(
        string title,
        string message,
        string? actionLabel = null,
        Action? actionCallback = null,
        TimeSpan? duration = null) =>
        Show(CreateMessage(title, message, NotificationSeverity.Error, actionLabel, actionCallback, duration));

    public void Dismiss(Guid id)
    {
        DisposeTimer(id);

        _dispatch(() =>
        {
            for (int i = 0; i < _notifications.Count; i++)
            {
                if (_notifications[i].Id == id)
                {
                    _notifications.RemoveAt(i);
                    break;
                }
            }
        });
    }

    public void Clear()
    {
        List<ITimer> timersToDispose;
        lock (_timersLock)
        {
            timersToDispose = [.. _timers.Values];
            _timers.Clear();
        }

        foreach (ITimer timer in timersToDispose)
        {
            timer.Dispose();
        }

        _dispatch(() => _notifications.Clear());
    }

    public void Dispose()
    {
        List<ITimer> timersToDispose;
        lock (_timersLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            timersToDispose = [.. _timers.Values];
            _timers.Clear();
        }

        foreach (ITimer timer in timersToDispose)
        {
            timer.Dispose();
        }
    }

    private static NotificationMessage CreateMessage(
        string title,
        string message,
        NotificationSeverity severity,
        string? actionLabel,
        Action? actionCallback,
        TimeSpan? duration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        return new NotificationMessage
        {
            Title = title,
            Message = message,
            Severity = severity,
            ActionLabel = actionLabel,
            ActionCallback = actionCallback,
            Duration = duration
        };
    }

    private void ScheduleAutoDismiss(NotificationMessage message)
    {
        TimeSpan effectiveDuration = message.Duration ?? DefaultDuration;
        if (effectiveDuration <= TimeSpan.Zero || effectiveDuration == Timeout.InfiniteTimeSpan)
        {
            return;
        }

        ITimer timer = _timeProvider.CreateTimer(OnTimerElapsed, message.Id, effectiveDuration, Timeout.InfiniteTimeSpan);
        lock (_timersLock)
        {
            if (_disposed)
            {
                timer.Dispose();
                return;
            }

            _timers[message.Id] = timer;
        }
    }

    private void OnTimerElapsed(object? state)
    {
        if (state is Guid id)
        {
            Dismiss(id);
        }
    }

    private void DisposeTimer(Guid id)
    {
        ITimer? timer;
        lock (_timersLock)
        {
            if (!_timers.Remove(id, out timer))
            {
                return;
            }
        }

        timer.Dispose();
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

    [LoggerMessage(Level = LogLevel.Debug, Message = "Notification shown ({Severity}): {Title}")]
    private static partial void LogNotificationShown(ILogger logger, NotificationSeverity severity, string title);
}
