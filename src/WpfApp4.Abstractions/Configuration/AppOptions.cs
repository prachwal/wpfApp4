using WpfApp4.Services;

namespace WpfApp4.Configuration;

public sealed class AppOptions
{
    public const string SectionName = "App";

    public string ApplicationTitle { get; set; } = "WpfApp4";

    public AppTheme DefaultTheme { get; set; } = AppTheme.System;

    public bool RememberWindowPlacement { get; set; } = true;

    public int MaxRecentFiles { get; set; } = 10;

    public bool EnableSingleInstance { get; set; } = true;

    public LoggingOptions Logging { get; set; } = new();

    public ModulesOptions Modules { get; set; } = new();

    public McpServerOptions McpServer { get; set; } = new();
}
