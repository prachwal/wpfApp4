using System.Diagnostics.CodeAnalysis;
using WpfApp4.Services;

namespace WpfApp4.Configuration;

public sealed record UserSettings
{
    public const int MinAutoSaveSeconds = 5;

    public const int MaxAutoSaveSeconds = 300;

    public AppTheme Theme { get; init; } = AppTheme.System;

    public bool ShowStatusBar { get; init; } = true;

    public bool ConfirmBeforeExit { get; init; }

    public bool MinimizeToTray { get; set; }

    public int AutoSaveIntervalSeconds { get; init; } = 30;

    public string Language { get; init; } = "pl-PL";

    public WindowPlacementSettings? WindowPlacement { get; init; }

    public bool IsNavigationPaneOpen { get; set; } = true;

    [SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "JSON-serializable user settings collection.")]
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "JSON-serializable user settings collection.")]
    public List<RecentFileEntry> RecentFiles { get; set; } = [];

    public static UserSettings Default { get; } = new();

    public static UserSettings CreateDefault(AppTheme defaultTheme) => new()
    {
        Theme = defaultTheme
    };

    public bool Equals(UserSettings? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return Theme == other.Theme
            && ShowStatusBar == other.ShowStatusBar
            && ConfirmBeforeExit == other.ConfirmBeforeExit
            && MinimizeToTray == other.MinimizeToTray
            && AutoSaveIntervalSeconds == other.AutoSaveIntervalSeconds
            && string.Equals(Language, other.Language, StringComparison.Ordinal)
            && Equals(WindowPlacement, other.WindowPlacement)
            && IsNavigationPaneOpen == other.IsNavigationPaneOpen
            && RecentFiles.SequenceEqual(other.RecentFiles);
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Theme);
        hash.Add(ShowStatusBar);
        hash.Add(ConfirmBeforeExit);
        hash.Add(MinimizeToTray);
        hash.Add(AutoSaveIntervalSeconds);
        hash.Add(Language, StringComparer.Ordinal);
        hash.Add(WindowPlacement);
        hash.Add(IsNavigationPaneOpen);

        foreach (RecentFileEntry entry in RecentFiles)
        {
            hash.Add(entry);
        }

        return hash.ToHashCode();
    }
}
