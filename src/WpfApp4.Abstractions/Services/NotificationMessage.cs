namespace WpfApp4.Services;

public enum NotificationSeverity
{
    Info,
    Success,
    Warning,
    Error
}

public sealed record NotificationMessage
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public required string Title { get; init; }

    public required string Message { get; init; }

    public NotificationSeverity Severity { get; init; } = NotificationSeverity.Info;

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public TimeSpan? Duration { get; init; }

    public string? ActionLabel { get; init; }

    public Action? ActionCallback { get; init; }
}
