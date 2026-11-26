using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Tests;

public sealed class NotificationServiceTests
{
    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly List<ManualTimer> _timers = [];

        public int ActiveTimerCount => _timers.Count;

        public void FireAll()
        {
            foreach (ManualTimer timer in _timers.ToArray())
            {
                timer.Fire();
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ManualTimer timer = new(this, callback, state);
            _timers.Add(timer);
            return timer;
        }

        private void Remove(ManualTimer timer) => _timers.Remove(timer);

        private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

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
    public void ShowHelpers_AddNotificationsWithExpectedSeveritiesAndAllowDismissAndClear()
    {
        ManualTimeProvider timeProvider = new();
        using NotificationService service = new(NullLogger<NotificationService>.Instance, timeProvider);

        bool actionInvoked = false;
        NotificationMessage info = service.ShowInfo("Info", "Info message");
        NotificationMessage success = service.ShowSuccess("Success", "Success message", "Undo", () => actionInvoked = true);
        NotificationMessage warning = service.ShowWarning("Warning", "Warning message");
        NotificationMessage error = service.ShowError("Error", "Error message");

        Assert.Equal(4, service.Notifications.Count);
        Assert.Equal(NotificationSeverity.Info, info.Severity);
        Assert.Equal(NotificationSeverity.Success, success.Severity);
        Assert.Equal(NotificationSeverity.Warning, warning.Severity);
        Assert.Equal(NotificationSeverity.Error, error.Severity);
        Assert.Equal("Undo", success.ActionLabel);

        success.ActionCallback?.Invoke();
        Assert.True(actionInvoked);

        service.Dismiss(info.Id);
        Assert.Equal(3, service.Notifications.Count);
        Assert.DoesNotContain(info, service.Notifications);

        service.Clear();
        Assert.Empty(service.Notifications);
        Assert.Equal(0, timeProvider.ActiveTimerCount);
    }

    [Fact]
    public void AutoDismissTimer_RemovesNotificationWhenElapsed_AndStickyDoesNotScheduleTimer()
    {
        ManualTimeProvider timeProvider = new();
        using NotificationService service = new(NullLogger<NotificationService>.Instance, timeProvider);

        NotificationMessage autoDismiss = service.ShowInfo("Temp", "Auto dismiss", duration: TimeSpan.FromSeconds(3));
        Assert.Single(service.Notifications);
        Assert.Equal(1, timeProvider.ActiveTimerCount);

        timeProvider.FireAll();
        Assert.Empty(service.Notifications);
        Assert.Equal(0, timeProvider.ActiveTimerCount);

        NotificationMessage sticky = service.ShowError("Sticky", "Manual dismiss", duration: TimeSpan.Zero);
        Assert.Single(service.Notifications);
        Assert.Equal(0, timeProvider.ActiveTimerCount);

        service.Dismiss(sticky.Id);
        Assert.Empty(service.Notifications);
    }

    [Fact]
    public void Show_EnforcesMaxVisibleNotificationsLimit()
    {
        ManualTimeProvider timeProvider = new();
        using NotificationService service = new(NullLogger<NotificationService>.Instance, timeProvider);

        for (int i = 1; i <= NotificationService.MaxVisibleNotifications + 2; i++)
        {
            service.ShowInfo($"Title {i}", $"Message {i}");
        }

        Assert.Equal(NotificationService.MaxVisibleNotifications, service.Notifications.Count);
        Assert.Equal("Title 3", service.Notifications[0].Title);
        Assert.Equal($"Title {NotificationService.MaxVisibleNotifications + 2}", service.Notifications[^1].Title);
    }
}
