using System.Globalization;
using System.IO;
using System.Text;

namespace WpfApp4.Services.Logging;

public static class BootstrapCrashLogger
{
    private const string CrashLogFileName = "bootstrap-crash.log";
    private static readonly Lock WriteLock = new();

    public static string? TryWriteCrashLog(Exception exception, string? logDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        try
        {
            string targetDirectory = logDirectory is null
                ? FileLoggerProvider.ResolveLogDirectory(null)
                : logDirectory.Trim();

            Directory.CreateDirectory(targetDirectory);
            string filePath = Path.Combine(targetDirectory, CrashLogFileName);

            DateTimeOffset timestamp = TimeProvider.System.GetLocalNow();
            string entry = string.Create(
                CultureInfo.InvariantCulture,
                $"[{timestamp:yyyy-MM-dd HH:mm:ss.fff zzz}] {exception}{Environment.NewLine}{Environment.NewLine}");

            lock (WriteLock)
            {
                File.AppendAllText(filePath, entry, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            return filePath;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }
}
