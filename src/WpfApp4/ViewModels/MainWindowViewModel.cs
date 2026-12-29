using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.Views;

namespace WpfApp4.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private const string SettingsModuleId = "settings";

    private readonly INavigationService _navigationService;
    private readonly IThemeService _themeService;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly IDialogService _dialogService;
    private readonly IModuleCatalog _moduleCatalog;
    private readonly IMachineCatalog? _machineCatalog;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly IWindowFullscreenService _fullscreenService;
    private bool _isSyncingSelection;
    private bool _isSyncingSettings;
    private readonly MachineInstances? _machines;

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
        IModuleCatalog moduleCatalog,
        IServiceProvider serviceProvider,
        IOptions<AppOptions> options,
        ILogger<MainWindowViewModel> logger,
        IWindowFullscreenService fullscreenService,
        MachineInstances? machines = null,
        IMachineCatalog? machineCatalog = null)
    {
        _machines = machines;
        _machineCatalog = machineCatalog;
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
        ArgumentNullException.ThrowIfNull(moduleCatalog);
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(fullscreenService);

        _navigationService = navigationService;
        _themeService = themeService;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        _dialogService = dialogService;
        _moduleCatalog = moduleCatalog;
        _serviceProvider = serviceProvider;
        _logger = logger;
        _fullscreenService = fullscreenService;
        WindowStateService = windowStateService;
        NotificationService = notificationService;
        BackgroundTaskService = backgroundTaskService;
        TrayIconService = trayIconService;
        CommandRegistry = commandRegistry;

        WindowTitle = options.Value.ApplicationTitle;
        RuntimeInfo = RuntimeInformation.FrameworkDescription;
#if DEBUG
        IsDebugBuild = true;
#else
        IsDebugBuild = false;
#endif
        BuildConfigurationLabel = IsDebugBuild ? "DEBUG" : "RELEASE";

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

        RebuildNavigationItems();
        if (_machines is not null)
        {
            _machines.Changed += OnMachinesChanged; // both live as long as the application
        }

        RegisterCoreCommands();

        _navigationService.CurrentViewModelChanged += OnCurrentViewModelChanged;
        _themeService.ThemeChanged += OnThemeChanged;
        _userSettingsService.SettingsChanged += OnSettingsChanged;
        _localizationService.LanguageChanged += OnLanguageChanged;
        IsFullScreen = _fullscreenService.IsFullScreen;
        _fullscreenService.FullScreenChanged += OnFullScreenChanged;

        if (NavigationItems.Count > 0)
        {
            // The shell opens its first page while it is constructed; navigation failures are logged, not shown.
            _ = NavigateToStartupPageAsync(NavigationItems[0].ViewModelType);
        }

        UpdateStatusMessage();
    }

    public ILocalizationService Loc => _localizationService;

    private async Task NavigateToStartupPageAsync(Type viewModelType)
    {
        try
        {
            await _navigationService.NavigateToAsync(viewModelType).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogStartupNavigationFailed(_logger, viewModelType.Name, ex);
        }
    }

    public IWindowStateService WindowStateService { get; }

    public INotificationService NotificationService { get; }

    public IBackgroundTaskService BackgroundTaskService { get; }

    public ITrayIconService TrayIconService { get; }

    public ICommandRegistry CommandRegistry { get; }

    public string WindowTitle { get; }

    public string RuntimeInfo { get; }

    public bool IsDebugBuild { get; }

    public string BuildConfigurationLabel { get; }

    public ObservableCollection<NavigationItem> NavigationItems { get; } = [];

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
    public partial bool IsFullScreen { get; set; }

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

    [RelayCommand]
    private void ToggleFullScreen() => _fullscreenService.ToggleFullScreen();

    [RelayCommand]
    private void ExitFullScreen() => _fullscreenService.SetFullScreen(false);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private async Task GoBackAsync()
    {
        await _navigationService.GoBackAsync().ConfigureAwait(true);
    }

    private bool CanGoBack() => _navigationService.CanGoBack;

    [RelayCommand(CanExecute = nameof(CanOpenSettings))]
    private async Task OpenSettingsAsync()
    {
        if (GetModuleViewModelType(SettingsModuleId) is { } viewModelType)
        {
            await _navigationService.NavigateToAsync(viewModelType).ConfigureAwait(true);
        }
    }

    private bool CanOpenSettings() => GetModuleViewModelType(SettingsModuleId) is not null;

    private Type? GetModuleViewModelType(string moduleId)
    {
        if (!_moduleCatalog.IsModuleLoaded(moduleId))
        {
            return null;
        }

        IAppModule? module = _moduleCatalog.GetModule(moduleId);
        if (module is null)
        {
            return null;
        }

        IReadOnlyList<ModuleNavigationDescriptor> navigationItems = module.GetNavigationItems();
        return navigationItems.Count > 0 ? navigationItems[0].ViewModelType : null;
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

        NavigationItem item = NavigationItems[index];
        await _navigationService.NavigateToAsync(item.ViewModelType, item.Machine).ConfigureAwait(true);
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
    private async Task ExecuteCommandPaletteItemAsync(CommandPaletteItem? item)
    {
        CommandPaletteItem? target = item ?? FilteredCommands.FirstOrDefault();
        if (target is null)
        {
            return;
        }

        IsCommandPaletteOpen = false;
        if (target.CanExecute is null || target.CanExecute())
        {
            try
            {
                await target.Execute().ConfigureAwait(true);
                LogCommandPaletteItemExecuted(_logger, target.Id);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                LogCommandPaletteItemFailed(_logger, target.Id, ex);
            }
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
        bool navigated = await _navigationService.NavigateToAsync(item.ViewModelType, item.Machine).ConfigureAwait(true);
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

    // Machine pages are listed only for the machines on the start page, one entry per copy; other pages always.
    private void RebuildNavigationItems()
    {
        bool wasSyncing = _isSyncingSelection;
        _isSyncingSelection = true;
        try
        {
            NavigationItems.Clear();
            foreach (ModuleNavigationDescriptor page in _moduleCatalog.LoadedModules
                .SelectMany(module => module.GetNavigationItems())
                .OrderBy(item => item.Order))
            {
                string label = _localizationService.GetString(page.LabelKey);
                if (_machines?.IsMachine(page.ViewModelType) != true)
                {
                    NavigationItems.Add(new NavigationItem(page.LabelKey, label, page.Glyph, page.ViewModelType, page.Id)
                    {
                        Badge = ResolveBadge(page.Id),
                    });
                    continue;
                }

                foreach (MachineInstance machine in _machines.Items.Where(item => item.ModuleId == page.Id).OrderBy(item => item.Number))
                {
                    NavigationItems.Add(new NavigationItem(
                        page.LabelKey, machine.WithNumber(label, " #"), page.Glyph, page.ViewModelType, page.Id)
                    {
                        Machine = machine,
                        Badge = ResolveBadge(page.Id),
                    });
                }
            }
        }
        finally
        {
            _isSyncingSelection = wasSyncing;
        }
    }

    /// <summary>The machine's badge: the module presentation, or null for non-machine pages.</summary>
    private MachineBadgeView? ResolveBadge(string moduleId)
    {
        MachinePresentation? presentation = _machineCatalog?.Find(moduleId);
        return presentation is null ? null : new MachineBadgeView { Presentation = presentation };
    }

    private void OnMachinesChanged()
    {
        RebuildNavigationItems();
        if (CurrentViewModel is not null)
        {
            SyncSelectedNavigationItem(CurrentViewModel);
        }
    }

    private void RegisterCoreCommands()
    {
        string navCategory = _localizationService.GetString("Cmd_CategoryNavigation");
        string viewCategory = _localizationService.GetString("Cmd_CategoryView");
        string appCategory = _localizationService.GetString("Cmd_CategoryApp");

        CommandRegistry.Register(new CommandPaletteItem(
            "nav.back",
            _localizationService.GetString("Cmd_GoBack"),
            navCategory,
            "Alt+Left",
            async () => await GoBackAsync().ConfigureAwait(true),
            CanGoBack));

        CommandRegistry.Register(new CommandPaletteItem(
            "view.toggle_pane",
            _localizationService.GetString("Cmd_TogglePane"),
            viewCategory,
            "Ctrl+B",
            () => { TogglePane(); return Task.CompletedTask; }));

        CommandRegistry.Register(new CommandPaletteItem(
            "view.fullscreen",
            _localizationService.GetString("Cmd_ToggleFullScreen"),
            viewCategory,
            "F11",
            () => { ToggleFullScreen(); return Task.CompletedTask; }));

        CommandRegistry.Register(new CommandPaletteItem(
            "app.command_palette",
            _localizationService.GetString("CommandPalette_OpenTitle"),
            appCategory,
            "Ctrl+K",
            () => { ToggleCommandPalette(); return Task.CompletedTask; }));

        foreach (IAppModule module in _moduleCatalog.LoadedModules)
        {
            module.RegisterCommands(CommandRegistry, _serviceProvider);
        }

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
            SelectedNavigationItem = NavigationItems.FirstOrDefault(item => item.Machine is { } machine
                ? ReferenceEquals(machine.ViewModel, viewModel)
                : item.ViewModelType == viewModel.GetType());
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

    private void OnFullScreenChanged(object? sender, bool isFullScreen) => IsFullScreen = isFullScreen;

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        OnMachinesChanged(); // rebuilds every label in the new language

        UpdateTrayLabels();
        RegisterCoreCommands();
        UpdateStatusMessage();
    }

    private void UpdateStatusMessage()
    {
        string activeView = CurrentViewModel is { } page
            ? page.Title + (page as MachineViewModelBase)?.CopySuffix
            : NavigationItems.Count > 0 ? NavigationItems[0].Label : WindowTitle;
        string themeName = _localizationService.GetThemeDisplayName(_themeService.CurrentTheme);
        StatusMessage = _localizationService.Format("StatusBar_Format", activeView, themeName);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to persist navigation pane state.")]
    private static partial void LogPersistPaneStateFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Executed command palette item '{CommandId}'.")]
    private static partial void LogCommandPaletteItemExecuted(ILogger logger, string commandId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Command palette item failed (CommandId={CommandId}).")]
    private static partial void LogCommandPaletteItemFailed(ILogger logger, string commandId, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Startup navigation to '{ViewModelName}' failed.")]
    private static partial void LogStartupNavigationFailed(ILogger logger, string viewModelName, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Application exit cancelled by user confirmation.")]
    private static partial void LogExitCancelled(ILogger logger);
}
