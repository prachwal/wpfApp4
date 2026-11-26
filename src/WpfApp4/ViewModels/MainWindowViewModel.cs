using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly INavigationService _navigationService;
    private readonly IThemeService _themeService;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly IDialogService _dialogService;
    private readonly ILogger<MainWindowViewModel> _logger;
    private bool _isSyncingSelection;
    private bool _isSyncingSettings;

    public MainWindowViewModel(
        INavigationService navigationService,
        IThemeService themeService,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IDialogService dialogService,
        IWindowStateService windowStateService,
        INotificationService notificationService,
        IBackgroundTaskService backgroundTaskService,
        ITrayIconService trayIconService,
        ICommandRegistry commandRegistry,
        IOptions<AppOptions> options,
        ILogger<MainWindowViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(navigationService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(dialogService);
        ArgumentNullException.ThrowIfNull(windowStateService);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(backgroundTaskService);
        ArgumentNullException.ThrowIfNull(trayIconService);
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _navigationService = navigationService;
        _themeService = themeService;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        _dialogService = dialogService;
        _logger = logger;
        WindowStateService = windowStateService;
        NotificationService = notificationService;
        BackgroundTaskService = backgroundTaskService;
        TrayIconService = trayIconService;
        CommandRegistry = commandRegistry;

        WindowTitle = options.Value.ApplicationTitle;
        RuntimeInfo = RuntimeInformation.FrameworkDescription;

        _isSyncingSettings = true;
        try
        {
            IsStatusBarVisible = _userSettingsService.Current.ShowStatusBar;
            IsPaneOpen = _userSettingsService.Current.IsNavigationPaneOpen;
            MinimizeToTray = _userSettingsService.Current.MinimizeToTray;
        }
        finally
        {
            _isSyncingSettings = false;
        }

        TrayIconService.Initialize(WindowTitle);
        UpdateTrayLabels();

        NavigationItems =
        [
            new NavigationItem("Nav_Home", _localizationService.GetString("Nav_Home"), "\uE80F", typeof(HomeViewModel)),
            new NavigationItem("Nav_Workspace", _localizationService.GetString("Nav_Workspace"), "\uE8F1", typeof(WorkspaceViewModel)),
            new NavigationItem("Nav_Diagnostics", _localizationService.GetString("Nav_Diagnostics"), "\uE9D9", typeof(DiagnosticsViewModel)),
            new NavigationItem("Nav_Settings", _localizationService.GetString("Nav_Settings"), "\uE713", typeof(SettingsViewModel))
        ];

        RegisterCoreCommands();

        _navigationService.CurrentViewModelChanged += OnCurrentViewModelChanged;
        _themeService.ThemeChanged += OnThemeChanged;
        _userSettingsService.SettingsChanged += OnSettingsChanged;
        _localizationService.LanguageChanged += OnLanguageChanged;

        _navigationService.NavigateTo<HomeViewModel>();
        UpdateStatusMessage();
    }

    public ILocalizationService Loc => _localizationService;

    public IWindowStateService WindowStateService { get; }

    public INotificationService NotificationService { get; }

    public IBackgroundTaskService BackgroundTaskService { get; }

    public ITrayIconService TrayIconService { get; }

    public ICommandRegistry CommandRegistry { get; }

    public string WindowTitle { get; }

    public string RuntimeInfo { get; }

    public IReadOnlyList<NavigationItem> NavigationItems { get; }

    public ObservableCollection<CommandPaletteItem> FilteredCommands { get; } = [];

    [ObservableProperty]
    public partial NavigationItem? SelectedNavigationItem { get; set; }

    [ObservableProperty]
    public partial ViewModelBase? CurrentViewModel { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsStatusBarVisible { get; set; }

    [ObservableProperty]
    public partial bool IsPaneOpen { get; set; }

    [ObservableProperty]
    public partial bool MinimizeToTray { get; set; }

    [ObservableProperty]
    public partial bool IsCommandPaletteOpen { get; set; }

    [ObservableProperty]
    public partial string CommandPaletteQuery { get; set; } = string.Empty;

    public bool HasFilteredCommands => FilteredCommands.Count > 0;

    [RelayCommand]
    private void TogglePane()
    {
        IsPaneOpen = !IsPaneOpen;
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private async Task GoBackAsync()
    {
        await _navigationService.GoBackAsync().ConfigureAwait(true);
    }

    private bool CanGoBack() => _navigationService.CanGoBack;

    [RelayCommand]
    private void OpenSettings()
    {
        _navigationService.NavigateTo<SettingsViewModel>();
    }

    [RelayCommand]
    private async Task NavigateByIndexAsync(object? parameter)
    {
        int index = parameter switch
        {
            int i => i,
            string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) => parsed,
            _ => -1
        };

        if (index < 0 || index >= NavigationItems.Count)
        {
            return;
        }

        await _navigationService.NavigateToAsync(NavigationItems[index].ViewModelType).ConfigureAwait(true);
    }

    [RelayCommand]
    private void ToggleCommandPalette()
    {
        if (IsCommandPaletteOpen)
        {
            IsCommandPaletteOpen = false;
            return;
        }

        CommandPaletteQuery = string.Empty;
        RefreshCommandPalette();
        IsCommandPaletteOpen = true;
    }

    [RelayCommand]
    private void CloseCommandPalette()
    {
        IsCommandPaletteOpen = false;
    }

    [RelayCommand]
    private void ExecuteCommandPaletteItem(CommandPaletteItem? item)
    {
        CommandPaletteItem? target = item ?? FilteredCommands.FirstOrDefault();
        if (target is null)
        {
            return;
        }

        IsCommandPaletteOpen = false;
        if (target.CanExecute is null || target.CanExecute())
        {
            target.Execute();
            LogCommandPaletteItemExecuted(_logger, target.Id);
        }
    }

    [RelayCommand]
    private void DismissNotification(NotificationMessage? notification)
    {
        if (notification is not null)
        {
            NotificationService.Dismiss(notification.Id);
        }
    }

    [RelayCommand]
    private void ExecuteNotificationAction(NotificationMessage? notification)
    {
        if (notification is null)
        {
            return;
        }

        notification.ActionCallback?.Invoke();
        NotificationService.Dismiss(notification.Id);
    }

    [RelayCommand]
    private void ConfirmExit(CancelEventArgs? args)
    {
        if (args is null || args.Cancel || !_userSettingsService.Current.ConfirmBeforeExit)
        {
            return;
        }

        DialogResult result = _dialogService.ShowConfirm(
            _localizationService.GetString("App_ExitConfirmTitle"),
            _localizationService.GetString("App_ExitConfirmMessage"));

        if (result != DialogResult.Yes)
        {
            args.Cancel = true;
            LogExitCancelled(_logger);
        }
    }

    partial void OnCommandPaletteQueryChanged(string value)
    {
        RefreshCommandPalette();
    }

    partial void OnIsPaneOpenChanged(bool value)
    {
        if (_isSyncingSettings || _userSettingsService.Current.IsNavigationPaneOpen == value)
        {
            return;
        }

        _ = PersistPaneStateAsync(value);
    }

    partial void OnSelectedNavigationItemChanged(NavigationItem? value)
    {
        if (_isSyncingSelection || value is null)
        {
            return;
        }

        _ = NavigateFromSelectionAsync(value);
    }

    private async Task NavigateFromSelectionAsync(NavigationItem item)
    {
        bool navigated = await _navigationService.NavigateToAsync(item.ViewModelType).ConfigureAwait(true);
        if (!navigated && CurrentViewModel is not null)
        {
            SyncSelectedNavigationItem(CurrentViewModel);
        }
    }

    private async Task PersistPaneStateAsync(bool isPaneOpen)
    {
        try
        {
            await _userSettingsService.UpdateAsync(
                current => current with { IsNavigationPaneOpen = isPaneOpen },
                CancellationToken.None).ConfigureAwait(true);
        }
        catch (IOException ex)
        {
            LogPersistPaneStateFailed(_logger, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogPersistPaneStateFailed(_logger, ex);
        }
    }

    private void RegisterCoreCommands()
    {
        string navCategory = _localizationService.GetString("Cmd_CategoryNavigation");
        string viewCategory = _localizationService.GetString("Cmd_CategoryView");
        string appCategory = _localizationService.GetString("Cmd_CategoryApp");

        CommandRegistry.Register(new CommandPaletteItem(
            "nav.home",
            _localizationService.GetString("Cmd_GoHome"),
            navCategory,
            "Ctrl+1",
            () => _navigationService.NavigateTo<HomeViewModel>()));

        CommandRegistry.Register(new CommandPaletteItem(
            "nav.workspace",
            _localizationService.GetString("Cmd_GoWorkspace"),
            navCategory,
            "Ctrl+2",
            () => _navigationService.NavigateTo<WorkspaceViewModel>()));

        CommandRegistry.Register(new CommandPaletteItem(
            "nav.diagnostics",
            _localizationService.GetString("Cmd_GoDiagnostics"),
            navCategory,
            "Ctrl+3",
            () => _navigationService.NavigateTo<DiagnosticsViewModel>()));

        CommandRegistry.Register(new CommandPaletteItem(
            "nav.settings",
            _localizationService.GetString("Cmd_GoSettings"),
            navCategory,
            "Ctrl+,",
            OpenSettings));

        CommandRegistry.Register(new CommandPaletteItem(
            "nav.back",
            _localizationService.GetString("Cmd_GoBack"),
            navCategory,
            "Alt+Left",
            () => _ = GoBackAsync(),
            CanGoBack));

        CommandRegistry.Register(new CommandPaletteItem(
            "view.toggle_pane",
            _localizationService.GetString("Cmd_TogglePane"),
            viewCategory,
            "Ctrl+B",
            TogglePane));

        CommandRegistry.Register(new CommandPaletteItem(
            "app.command_palette",
            _localizationService.GetString("CommandPalette_OpenTitle"),
            appCategory,
            "Ctrl+K",
            ToggleCommandPalette));

        RefreshCommandPalette();
    }

    private void RefreshCommandPalette()
    {
        IReadOnlyList<CommandPaletteItem> matches = CommandRegistry.Search(CommandPaletteQuery);
        FilteredCommands.Clear();
        foreach (CommandPaletteItem match in matches)
        {
            FilteredCommands.Add(match);
        }

        OnPropertyChanged(nameof(HasFilteredCommands));
    }

    private void UpdateTrayLabels()
    {
        TrayIconService.UpdateLabels(
            _localizationService.GetString("Tray_ShowWindow"),
            _localizationService.GetString("Tray_Exit"));
    }

    private void OnCurrentViewModelChanged(object? sender, ViewModelBase viewModel)
    {
        CurrentViewModel = viewModel;
        SyncSelectedNavigationItem(viewModel);
        GoBackCommand.NotifyCanExecuteChanged();
        UpdateStatusMessage();
    }

    private void SyncSelectedNavigationItem(ViewModelBase viewModel)
    {
        _isSyncingSelection = true;
        try
        {
            SelectedNavigationItem = NavigationItems.FirstOrDefault(
                item => item.ViewModelType == viewModel.GetType());
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    private void OnThemeChanged(object? sender, AppTheme theme)
    {
        UpdateStatusMessage();
    }

    private void OnSettingsChanged(object? sender, UserSettings settings)
    {
        _isSyncingSettings = true;
        try
        {
            IsStatusBarVisible = settings.ShowStatusBar;
            IsPaneOpen = settings.IsNavigationPaneOpen;
            MinimizeToTray = settings.MinimizeToTray;
        }
        finally
        {
            _isSyncingSettings = false;
        }
    }

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        foreach (NavigationItem item in NavigationItems)
        {
            item.Label = _localizationService.GetString(item.LabelKey);
        }

        UpdateTrayLabels();
        RegisterCoreCommands();
        UpdateStatusMessage();
    }

    private void UpdateStatusMessage()
    {
        string activeView = CurrentViewModel?.Title ?? _localizationService.GetString("Nav_Home");
        string themeName = _localizationService.GetThemeDisplayName(_themeService.CurrentTheme);
        StatusMessage = _localizationService.Format("StatusBar_Format", activeView, themeName);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to persist navigation pane state.")]
    private static partial void LogPersistPaneStateFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Executed command palette item '{CommandId}'.")]
    private static partial void LogCommandPaletteItemExecuted(ILogger logger, string commandId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Application exit cancelled by user confirmation.")]
    private static partial void LogExitCancelled(ILogger logger);
}
