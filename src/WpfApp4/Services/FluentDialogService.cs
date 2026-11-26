using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services.Logging;
using WpfApp4.ViewModels;
using WpfApp4.Views.Dialogs;

namespace WpfApp4.Services;

public sealed partial class FluentDialogService : IDialogService
{
    private readonly ILocalizationService _localizationService;
    private readonly IDispatcherService _dispatcherService;
    private readonly Func<DialogViewModel, FluentDialogWindow> _windowFactory;
    private readonly ILogger<FluentDialogService> _logger;
    private readonly string _logDirectory;

    public FluentDialogService(
        ILocalizationService localizationService,
        IOptions<AppOptions> options,
        IDispatcherService dispatcherService,
        Func<DialogViewModel, FluentDialogWindow> windowFactory,
        ILogger<FluentDialogService> logger)
    {
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dispatcherService);
        ArgumentNullException.ThrowIfNull(windowFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _localizationService = localizationService;
        _dispatcherService = dispatcherService;
        _windowFactory = windowFactory;
        _logger = logger;
        _logDirectory = FileLoggerProvider.ResolveLogDirectory(options.Value.Logging);
    }

    public DialogResult Show(DialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_dispatcherService.CheckAccess())
        {
            return ShowCore(request);
        }

        DialogResult result = DialogResult.Cancel;
        _dispatcherService.InvokeAsync(() => result = ShowCore(request)).GetAwaiter().GetResult();
        return result;
    }

    private DialogResult ShowCore(DialogRequest request)
    {
        DialogViewModel viewModel = new(
            request,
            _localizationService,
            CopyTextToClipboard,
            OpenLogsFolder);

        FluentDialogWindow window = _windowFactory(viewModel);
        window.DataContext ??= viewModel;

        Window? owner = Application.Current?.MainWindow;
        if (owner is not null && owner.IsVisible && !ReferenceEquals(owner, window))
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.ShowDialog();

        return viewModel.SelectedDialogResult
            ?? (request.Buttons == DialogButtons.Ok ? DialogResult.Ok : DialogResult.Cancel);
    }

    public DialogResult ShowInfo(string title, string message, string? details = null) =>
        Show(new DialogRequest
        {
            Title = title,
            Message = message,
            Severity = DialogSeverity.Info,
            Buttons = DialogButtons.Ok,
            Details = details
        });

    public DialogResult ShowWarning(string title, string message, string? details = null) =>
        Show(new DialogRequest
        {
            Title = title,
            Message = message,
            Severity = DialogSeverity.Warning,
            Buttons = DialogButtons.Ok,
            Details = details
        });

    public DialogResult ShowError(string title, string message, string? details = null, bool showOpenLogsButton = true) =>
        Show(new DialogRequest
        {
            Title = title,
            Message = message,
            Severity = DialogSeverity.Error,
            Buttons = DialogButtons.Ok,
            Details = details,
            ShowOpenLogsButton = showOpenLogsButton
        });

    public DialogResult ShowConfirm(string title, string message, bool allowCancel = false) =>
        Show(new DialogRequest
        {
            Title = title,
            Message = message,
            Severity = DialogSeverity.Question,
            Buttons = allowCancel ? DialogButtons.YesNoCancel : DialogButtons.YesNo
        });

    private void CopyTextToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException ex)
        {
            LogClipboardCopyFailed(_logger, ex);
        }
    }

    private void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(_logDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _logDirectory,
                UseShellExecute = true
            });
        }
        catch (Win32Exception ex)
        {
            LogOpenLogsFolderFailed(_logger, _logDirectory, ex);
        }
        catch (IOException ex)
        {
            LogOpenLogsFolderFailed(_logger, _logDirectory, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to copy dialog details to clipboard.")]
    private static partial void LogClipboardCopyFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to open logs directory '{Directory}'.")]
    private static partial void LogOpenLogsFolderFailed(ILogger logger, string directory, Exception exception);
}
