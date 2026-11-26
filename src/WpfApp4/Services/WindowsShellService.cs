using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Extensions.Logging;

namespace WpfApp4.Services;

public sealed partial class WindowsShellService : IShellService
{
    private readonly ILogger<WindowsShellService> _logger;

    public WindowsShellService(ILogger<WindowsShellService> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public bool OpenFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return false;
        }

        return TryStartProcess(new ProcessStartInfo
        {
            FileName = Path.GetFullPath(folderPath),
            UseShellExecute = true
        });
    }

    public bool SelectFileInExplorer(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        string fullPath = Path.GetFullPath(filePath);
        return TryStartProcess(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{fullPath}\"",
            UseShellExecute = true
        });
    }

    public bool OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            LogBlockedUnsafeUrl(_logger, uri.Scheme);
            return false;
        }

        return TryStartProcess(new ProcessStartInfo
        {
            FileName = uri.AbsoluteUri,
            UseShellExecute = true
        });
    }

    private bool TryStartProcess(ProcessStartInfo startInfo)
    {
        try
        {
            Process.Start(startInfo);
            return true;
        }
        catch (Win32Exception ex)
        {
            LogShellExecutionFailed(_logger, startInfo.FileName, ex);
            return false;
        }
        catch (InvalidOperationException ex)
        {
            LogShellExecutionFailed(_logger, startInfo.FileName, ex);
            return false;
        }
        catch (IOException ex)
        {
            LogShellExecutionFailed(_logger, startInfo.FileName, ex);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Blocked opening URL with unsupported scheme '{Scheme}'.")]
    private static partial void LogBlockedUnsafeUrl(ILogger logger, string scheme);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to start shell process '{Target}'.")]
    private static partial void LogShellExecutionFailed(ILogger logger, string target, Exception exception);
}
