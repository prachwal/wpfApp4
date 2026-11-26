using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Extensions.Logging;

namespace WpfApp4.Services;

public sealed partial class WpfClipboardService : IClipboardService
{
    private readonly ILogger<WpfClipboardService> _logger;

    public WpfClipboardService(ILogger<WpfClipboardService> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException ex)
        {
            LogClipboardWriteFailed(_logger, ex);
        }
    }

    public string? GetText()
    {
        try
        {
            return Clipboard.ContainsText() ? Clipboard.GetText() : null;
        }
        catch (ExternalException ex)
        {
            LogClipboardReadFailed(_logger, ex);
            return null;
        }
    }

    public bool ContainsText()
    {
        try
        {
            return Clipboard.ContainsText();
        }
        catch (ExternalException ex)
        {
            LogClipboardReadFailed(_logger, ex);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to write text to clipboard.")]
    private static partial void LogClipboardWriteFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read text from clipboard.")]
    private static partial void LogClipboardReadFailed(ILogger logger, Exception exception);
}
