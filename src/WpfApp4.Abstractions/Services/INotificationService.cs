using System.Collections.ObjectModel;

namespace WpfApp4.Services;

public interface INotificationService
{
    ReadOnlyObservableCollection<NotificationMessage> Notifications { get; }

    NotificationMessage Show(NotificationMessage message);

    NotificationMessage ShowInfo(
        string title,
        string message,
        string? actionLabel = null,
        Action? actionCallback = null,
        TimeSpan? duration = null);

    NotificationMessage ShowSuccess(
        string title,
        string message,
        string? actionLabel = null,
        Action? actionCallback = null,
        TimeSpan? duration = null);

    NotificationMessage ShowWarning(
        string title,
        string message,
        string? actionLabel = null,
        Action? actionCallback = null,
        TimeSpan? duration = null);

    NotificationMessage ShowError(
        string title,
        string message,
        string? actionLabel = null,
        Action? actionCallback = null,
        TimeSpan? duration = null);

    void Dismiss(Guid id);

    void Clear();
}
