using Microsoft.Extensions.Logging;

namespace WpfApp4.Configuration;

public sealed class LoggingOptions
{
    public const int DefaultRetentionDays = 7;

    public string LogDirectory { get; set; } = string.Empty;

    public LogLevel MinimumLevel { get; set; } = LogLevel.Information;

    public int RetentionDays { get; set; } = DefaultRetentionDays;
}
