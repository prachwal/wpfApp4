using WpfApp4.Services;

namespace WpfApp4.Configuration;

public sealed record UserSettings
{
    public const int MinAutoSaveSeconds = 5;

    public const int MaxAutoSaveSeconds = 300;

    public AppTheme Theme { get; init; } = AppTheme.System;

    public bool ShowStatusBar { get; init; } = true;

    public bool ConfirmBeforeExit { get; init; }

    public int AutoSaveIntervalSeconds { get; init; } = 30;

    public string Language { get; init; } = "pl-PL";

    public static UserSettings Default { get; } = new();

    public static UserSettings CreateDefault(AppTheme defaultTheme) => new()
    {
        Theme = defaultTheme
    };
}
