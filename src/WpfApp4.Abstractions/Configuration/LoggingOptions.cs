using System.IO;
using Microsoft.Extensions.Logging;

namespace WpfApp4.Configuration;

public sealed class LoggingOptions
{
    public const int DefaultRetentionDays = 7;

    public string LogDirectory { get; set; } = string.Empty;

    public LogLevel MinimumLevel { get; set; } = LogLevel.Information;

    public int RetentionDays { get; set; } = DefaultRetentionDays;

    public static string ResolveLogDirectory(LoggingOptions? options)
    {
        if (options is not null && !string.IsNullOrWhiteSpace(options.LogDirectory))
        {
            return options.LogDirectory.Trim();
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "WpfApp4", "Logs");
    }
}
