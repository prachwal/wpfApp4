namespace WpfApp4.Services;

public enum DialogSeverity
{
    Info,
    Warning,
    Error,
    Question
}

public enum DialogButtons
{
    Ok,
    YesNo,
    YesNoCancel
}

public enum DialogResult
{
    None,
    Ok,
    Yes,
    No,
    Cancel
}

public sealed record DialogRequest
{
    public required string Title { get; init; }

    public required string Message { get; init; }

    public DialogSeverity Severity { get; init; } = DialogSeverity.Info;

    public DialogButtons Buttons { get; init; } = DialogButtons.Ok;

    public string? Details { get; init; }

    public bool ShowOpenLogsButton { get; init; }
}
