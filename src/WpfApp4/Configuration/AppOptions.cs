using WpfApp4.Services;

namespace WpfApp4.Configuration;

public sealed class AppOptions
{
    public const string SectionName = "App";

    public string ApplicationTitle { get; set; } = "WpfApp4";

    public AppTheme DefaultTheme { get; set; } = AppTheme.System;
}
