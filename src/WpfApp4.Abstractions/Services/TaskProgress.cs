namespace WpfApp4.Services;

public sealed record TaskProgress
{
    public TaskProgress()
    {
    }

    public TaskProgress(double? percentage, string? message = null, bool isIndeterminate = false)
    {
        Percentage = percentage;
        Message = message;
        IsIndeterminate = isIndeterminate;
    }

    public double? Percentage { get; init; }

    public string? Message { get; init; }

    public bool IsIndeterminate { get; init; }
}
