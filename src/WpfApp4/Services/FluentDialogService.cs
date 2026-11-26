using System.IO;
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
    private readonly ILogger<FluentDialogService> _logger;
    private readonly ILocalizationService _localizationService;
    private readonly IDispatcherService _dispatcherService;
    private readonly IClipboardService _clipboardService;
    private readonly IShellService _shellService;
    private readonly Func<DialogViewModel, FluentDialogWindow> _windowFactory;
    private readonly string _logDirectory;

    public FluentDialogService(
        ILocalizationService localizationService,
        IOptions<AppOptions> options,
        IDispatcherService dispatcherService,
        IClipboardService clipboardService,
        IShellService shellService,
        Func<DialogViewModel, FluentDialogWindow> windowFactory,
        ILogger<FluentDialogService> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dispatcherService);
        ArgumentNullException.ThrowIfNull(clipboardService);
        ArgumentNullException.ThrowIfNull(shellService);
        ArgumentNullException.ThrowIfNull(windowFactory);

        _localizationService = localizationService;
        _dispatcherService = dispatcherService;
        _clipboardService = clipboardService;
        _shellService = shellService;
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
            _clipboardService.SetText,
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

    private void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(_logDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Called from the error dialog: it must not raise a second error.
            LogCreateLogsFolderFailed(_logger, _logDirectory, ex);
            return;
        }

        _shellService.OpenFolder(_logDirectory);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to create logs directory '{Directory}'.")]
    private static partial void LogCreateLogsFolderFailed(ILogger logger, string directory, Exception exception);
}
