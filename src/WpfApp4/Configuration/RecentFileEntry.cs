namespace WpfApp4.Configuration;

public sealed record RecentFileEntry
{
    public string Path { get; init; } = string.Empty;

    public string DisplayName { get; init; } = string.Empty;

    public DateTimeOffset LastOpenedUtc { get; init; }

    public bool IsPinned { get; init; }
}
