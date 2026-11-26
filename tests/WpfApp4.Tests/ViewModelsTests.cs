using System.ComponentModel;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Tests;

public sealed class ViewModelsTests
{
    private sealed class StubVersionProvider(string version) : IAppVersionProvider
    {
        public string InformationalVersion => version;

        public string FileVersion => $"{version}.0";
    }

    private sealed class InMemoryUserSettingsService(UserSettings? initial = null, AppTheme defaultTheme = AppTheme.System)
        : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = initial ?? UserSettings.CreateDefault(defaultTheme);

        public string SettingsFilePath => @"C:\Temp\WpfApp4\settings.json";

        public event EventHandler<UserSettings>? SettingsChanged;

        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default)
        {
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }

        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(settings);
            Current = settings;
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }

        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(updater);
            UserSettings next = updater(Current);
            if (ReferenceEquals(next, Current))
            {
                return Task.FromResult(Current);
            }

            Current = next;
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            Current = UserSettings.CreateDefault(defaultTheme);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }
    }

    private sealed class StubDialogService(DialogResult confirmResult = DialogResult.Yes) : IDialogService
    {
        public int ConfirmCallCount { get; private set; }

        public DialogResult Show(DialogRequest request) => confirmResult;

        public DialogResult ShowInfo(string title, string message, string? details = null) => DialogResult.Ok;

        public DialogResult ShowWarning(string title, string message, string? details = null) => DialogResult.Ok;

        public DialogResult ShowError(string title, string message, string? details = null, bool showOpenLogsButton = true) => DialogResult.Ok;

        public DialogResult ShowConfirm(string title, string message, bool allowCancel = false)
        {
            ConfirmCallCount++;
            return confirmResult;
        }
    }

    private sealed class StubWindowStateService : IWindowStateService
    {
        public void Restore(Window window)
        {
        }

        public Task SaveAsync(Window window, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public WindowPlacementSettings ClampToScreen(WindowPlacementSettings placement, ScreenRect virtualScreen) =>
            placement;
    }

    private sealed class StubShellService : IShellService
    {
        public string? OpenedFolder { get; private set; }

        public bool OpenFolder(string folderPath)
        {
            OpenedFolder = folderPath;
            return true;
        }

        public bool SelectFileInExplorer(string filePath) => true;

        public bool OpenUrl(string url) => true;
    }

    private sealed class StubClipboardService : IClipboardService
    {
        public string? Text { get; private set; }

        public void SetText(string text) => Text = text;

        public string? GetText() => Text;

        public bool ContainsText() => Text is not null;
    }

    private sealed class StubLogReaderService : ILogReaderService
    {
        public string LogDirectory => @"C:\Temp\WpfApp4\Logs";

        public Task<IReadOnlyList<LogEntry>> ReadLogsAsync(
            Microsoft.Extensions.Logging.LogLevel? minimumLevel = null,
            string? searchText = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LogEntry>>([]);
    }

    private sealed class StubTrayIconService : ITrayIconService
    {
        public bool IsVisible { get; private set; }

        public event EventHandler? ShowRequested
        {
            add { }
            remove { }
        }

        public event EventHandler? ExitRequested
        {
            add { }
            remove { }
        }

        public void Initialize(string tooltip)
        {
        }

        public void Show() => IsVisible = true;

        public void Hide() => IsVisible = false;

        public void UpdateTooltip(string tooltip)
        {
        }

        public void UpdateLabels(string showLabel, string exitLabel)
        {
        }

        public void Dispose()
        {
        }
    }

    private static ServiceProvider CreateMainWindowServiceProvider(
        InMemoryUserSettingsService? settingsService = null,
        StubDialogService? dialogService = null)
    {
        ServiceCollection services = new();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<IDispatcherService, WpfDispatcherService>();
        services.AddSingleton(Options.Create(new AppOptions { ApplicationTitle = "WpfApp4" }));
        services.AddSingleton<IAppVersionProvider>(new StubVersionProvider("0.0.1"));
        services.AddSingleton<IUserSettingsService>(settingsService ?? new InMemoryUserSettingsService());
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IDialogService>(dialogService ?? new StubDialogService());
        services.AddSingleton<IWindowStateService>(new StubWindowStateService());
        services.AddSingleton<IShellService>(new StubShellService());
        services.AddSingleton<IClipboardService>(new StubClipboardService());
        services.AddSingleton<ILogReaderService>(new StubLogReaderService());
        services.AddSingleton<ITrayIconService>(new StubTrayIconService());
        services.AddSingleton<ICommandRegistry, CommandRegistry>();
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<IBackgroundTaskService, BackgroundTaskService>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<WorkspaceViewModel>();
        services.AddSingleton<DiagnosticsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainWindowViewModel>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public void AppVersionProvider_ReadsCompiledAssemblyVersion()
    {
        AppVersionProvider provider = new();

        Assert.False(string.IsNullOrWhiteSpace(provider.InformationalVersion));
        Assert.False(string.IsNullOrWhiteSpace(provider.FileVersion));
        Assert.Matches(@"^\d+\.\d+\.\d+", provider.InformationalVersion);
        Assert.Matches(@"^\d+\.\d+\.\d+\.\d+$", provider.FileVersion);
    }

    [Fact]
    public void HomeViewModel_CounterCommands_UpdateStateAndCanExecute()
    {
        using ServiceProvider provider = CreateMainWindowServiceProvider();

        HomeViewModel vm = provider.GetRequiredService<HomeViewModel>();

        Assert.Equal("WpfApp4", vm.ApplicationTitle);
        Assert.Equal("0.0.1", vm.ApplicationVersion);
        Assert.Equal(0, vm.ClickCount);
        Assert.Equal("Licznik kliknięć: 0", vm.ClickCountText);
        Assert.False(vm.ResetCommand.CanExecute(null));

        vm.IncrementCommand.Execute(null);
        vm.IncrementCommand.Execute(null);

        Assert.Equal(2, vm.ClickCount);
        Assert.Equal("Licznik kliknięć: 2", vm.ClickCountText);
        Assert.True(vm.ResetCommand.CanExecute(null));

        vm.ResetCommand.Execute(null);

        Assert.Equal(0, vm.ClickCount);
        Assert.Equal("Licznik kliknięć: 0", vm.ClickCountText);
        Assert.False(vm.ResetCommand.CanExecute(null));
    }

    [Fact]
    public void WorkspaceViewModel_AddToggleRemoveAndClearCompleted_WorksAsExpected()
    {
        LocalizationService localizationService = new();
        WorkspaceViewModel vm = new(localizationService, NullLogger<WorkspaceViewModel>.Instance);
        int initialCount = vm.TotalCount;

        Assert.False(vm.AddItemCommand.CanExecute(null));

        vm.NewItemTitle = "  Nowe zadanie testowe  ";
        Assert.True(vm.AddItemCommand.CanExecute(null));

        vm.AddItemCommand.Execute(null);

        Assert.Equal(string.Empty, vm.NewItemTitle);
        Assert.Equal(initialCount + 1, vm.TotalCount);
        WorkspaceItem added = vm.Items.Last();
        Assert.Equal("Nowe zadanie testowe", added.Title);

        int completedBefore = vm.CompletedCount;
        added.IsCompleted = true;
        Assert.Equal(completedBefore + 1, vm.CompletedCount);

        vm.ClearCompletedCommand.Execute(null);
        Assert.Equal(0, vm.CompletedCount);
        Assert.DoesNotContain(added, vm.Items);
        Assert.False(vm.ClearCompletedCommand.CanExecute(null));
    }

    [Fact]
    public void WorkspaceViewModel_LiveSearchFilter_FiltersItemsAndSupportsClearSearch()
    {
        LocalizationService localizationService = new();
        localizationService.SetLanguage("en-US");
        WorkspaceViewModel vm = new(localizationService, NullLogger<WorkspaceViewModel>.Instance);

        Assert.Equal(3, vm.FilteredItems.Count);
        Assert.True(vm.HasFilteredItems);
        Assert.Null(vm.EmptyActionText);

        vm.SearchText = "domain";
        WorkspaceItem singleMatch = Assert.Single(vm.FilteredItems);
        Assert.Contains("domain", singleMatch.Title, StringComparison.OrdinalIgnoreCase);
        Assert.True(vm.HasFilteredItems);

        vm.SearchText = "non-existent-query";
        Assert.Empty(vm.FilteredItems);
        Assert.False(vm.HasFilteredItems);
        Assert.Equal("No matching items", vm.EmptyTitle);
        Assert.Equal("Clear filter", vm.EmptyActionText);

        vm.ClearSearchCommand.Execute(null);
        Assert.Equal(string.Empty, vm.SearchText);
        Assert.Equal(3, vm.FilteredItems.Count);
        Assert.True(vm.HasFilteredItems);

        vm.NewItemTitle = "Another unique item";
        vm.AddItemCommand.Execute(null);
        vm.SearchText = "unique";
        Assert.Single(vm.FilteredItems);
    }

    [Fact]
    public void WorkspaceViewModel_LanguageSwitch_UpdatesTitleAndSummary()
    {
        LocalizationService localizationService = new();
        WorkspaceViewModel vm = new(localizationService, NullLogger<WorkspaceViewModel>.Instance);

        Assert.Equal("Obszar roboczy", vm.Title);
        Assert.Equal("Ukończono 1 z 3 elementów", vm.SummaryText);

        localizationService.SetLanguage("en-US");

        Assert.Equal("Workspace", vm.Title);
        Assert.Equal("Completed 1 of 3 items", vm.SummaryText);
    }

    private static SettingsViewModel CreateSettingsViewModel(
        ThemeService themeService,
        IUserSettingsService settingsService,
        ILocalizationService localizationService,
        string version = "1.0.0",
        IShellService? shellService = null,
        INavigationService? navigationService = null)
    {
        ServiceCollection services = new();
        services.AddSingleton<HomeViewModel>(
            _ => new HomeViewModel(
                new NavigationService(new ServiceCollection().BuildServiceProvider()),
                new StubVersionProvider(version),
                localizationService,
                Options.Create(new AppOptions())));
        ServiceProvider emptyProvider = services.BuildServiceProvider();
        INavigationService nav = navigationService ?? new NavigationService(emptyProvider);

        return new SettingsViewModel(
            themeService,
            settingsService,
            new StubVersionProvider(version),
            localizationService,
            shellService ?? new StubShellService(),
            nav,
            Options.Create(new AppOptions()),
            NullLogger<SettingsViewModel>.Instance);
    }

    [Fact]
    public void SettingsViewModel_ChangingSelectedTheme_AppliesLivePreviewAndTracksDirtyState()
    {
        ThemeService themeService = new();
        InMemoryUserSettingsService settingsService = new();
        LocalizationService localizationService = new();
        SettingsViewModel vm = CreateSettingsViewModel(themeService, settingsService, localizationService, "0.0.2");

        Assert.Equal("0.0.2", vm.ApplicationVersion);
        Assert.Equal(settingsService.SettingsFilePath, vm.SettingsFilePath);
        Assert.Equal(AppTheme.System, vm.SelectedTheme);
        Assert.False(vm.HasUnsavedChanges);
        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.False(vm.RevertCommand.CanExecute(null));

        vm.SelectedTheme = AppTheme.Dark;
        Assert.Equal(AppTheme.Dark, themeService.CurrentTheme);
        Assert.True(vm.HasUnsavedChanges);
        Assert.True(vm.SaveCommand.CanExecute(null));
        Assert.True(vm.RevertCommand.CanExecute(null));

        themeService.ApplyTheme(AppTheme.Light);
        Assert.Equal(AppTheme.Light, vm.SelectedTheme);
        Assert.True(vm.HasUnsavedChanges);

        vm.SelectedTheme = AppTheme.System;
        Assert.False(vm.HasUnsavedChanges);
        Assert.False(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void SettingsViewModel_AutoSaveValidation_DisablesSaveWhenOutOfRange()
    {
        ThemeService themeService = new();
        InMemoryUserSettingsService settingsService = new();
        LocalizationService localizationService = new();
        SettingsViewModel vm = CreateSettingsViewModel(themeService, settingsService, localizationService);

        vm.AutoSaveIntervalSeconds = UserSettings.MinAutoSaveSeconds - 1;
        Assert.True(vm.HasUnsavedChanges);
        Assert.False(string.IsNullOrWhiteSpace(vm.ValidationMessage));
        Assert.False(vm.SaveCommand.CanExecute(null));

        vm.AutoSaveIntervalSeconds = UserSettings.MaxAutoSaveSeconds + 1;
        Assert.False(string.IsNullOrWhiteSpace(vm.ValidationMessage));
        Assert.False(vm.SaveCommand.CanExecute(null));

        vm.AutoSaveIntervalSeconds = 60;
        Assert.Null(vm.ValidationMessage);
        Assert.True(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_PersistsSettingsAndClearsDirtyState()
    {
        ThemeService themeService = new();
        InMemoryUserSettingsService settingsService = new();
        LocalizationService localizationService = new();
        SettingsViewModel vm = CreateSettingsViewModel(themeService, settingsService, localizationService);

        vm.SelectedTheme = AppTheme.Dark;
        vm.ShowStatusBar = false;
        vm.ConfirmBeforeExit = true;
        vm.MinimizeToTray = true;
        vm.AutoSaveIntervalSeconds = 90;
        vm.SelectedLanguage = "en-US";

        Assert.True(vm.SaveCommand.CanExecute(null));
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(AppTheme.Dark, settingsService.Current.Theme);
        Assert.False(settingsService.Current.ShowStatusBar);
        Assert.True(settingsService.Current.ConfirmBeforeExit);
        Assert.True(settingsService.Current.MinimizeToTray);
        Assert.Equal(90, settingsService.Current.AutoSaveIntervalSeconds);
        Assert.Equal("en-US", settingsService.Current.Language);
        Assert.Equal(AppTheme.Dark, themeService.CurrentTheme);
        Assert.Equal("en-US", localizationService.CurrentCulture.Name);
        Assert.False(vm.HasUnsavedChanges);
        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.Equal("Settings saved.", vm.StatusFeedback);
    }

    [Fact]
    public void SettingsViewModel_RevertCommand_RestoresSavedValuesThemeAndLanguage()
    {
        ThemeService themeService = new();
        themeService.ApplyTheme(AppTheme.Light);
        UserSettings saved = new()
        {
            Theme = AppTheme.Light,
            ShowStatusBar = true,
            ConfirmBeforeExit = false,
            MinimizeToTray = false,
            AutoSaveIntervalSeconds = 45,
            Language = "pl-PL"
        };
        InMemoryUserSettingsService settingsService = new(saved);
        LocalizationService localizationService = new();
        SettingsViewModel vm = CreateSettingsViewModel(themeService, settingsService, localizationService);

        vm.SelectedTheme = AppTheme.Dark;
        vm.ShowStatusBar = false;
        vm.ConfirmBeforeExit = true;
        vm.MinimizeToTray = true;
        vm.AutoSaveIntervalSeconds = 200;
        vm.SelectedLanguage = "en-US";

        Assert.Equal(AppTheme.Dark, themeService.CurrentTheme);
        Assert.Equal("en-US", localizationService.CurrentCulture.Name);
        Assert.Equal("Settings", vm.Title);
        Assert.Equal(["System", "Light", "Dark"], vm.AvailableThemes.Select(option => option.Label));
        Assert.True(vm.RevertCommand.CanExecute(null));

        vm.RevertCommand.Execute(null);

        Assert.Equal(AppTheme.Light, vm.SelectedTheme);
        Assert.Equal(AppTheme.Light, themeService.CurrentTheme);
        Assert.True(vm.ShowStatusBar);
        Assert.False(vm.ConfirmBeforeExit);
        Assert.False(vm.MinimizeToTray);
        Assert.Equal(45, vm.AutoSaveIntervalSeconds);
        Assert.Equal("pl-PL", vm.SelectedLanguage);
        Assert.Equal("pl-PL", localizationService.CurrentCulture.Name);
        Assert.Equal("Ustawienia", vm.Title);
        Assert.Equal(["Systemowy", "Jasny", "Ciemny"], vm.AvailableThemes.Select(option => option.Label));
        Assert.False(vm.HasUnsavedChanges);
        Assert.Null(vm.StatusFeedback);
    }

    [Fact]
    public async Task SettingsViewModel_ResetDefaultsCommand_RestoresDefaultsAndSyncsState()
    {
        ThemeService themeService = new();
        UserSettings initial = new()
        {
            Theme = AppTheme.Dark,
            ShowStatusBar = false,
            ConfirmBeforeExit = true,
            MinimizeToTray = true,
            AutoSaveIntervalSeconds = 180,
            Language = "en-US"
        };
        InMemoryUserSettingsService settingsService = new(initial, defaultTheme: AppTheme.System);
        LocalizationService localizationService = new();
        localizationService.SetLanguage(initial.Language);
        SettingsViewModel vm = CreateSettingsViewModel(themeService, settingsService, localizationService);

        await vm.ResetDefaultsCommand.ExecuteAsync(null);

        Assert.Equal(AppTheme.System, vm.SelectedTheme);
        Assert.Equal(AppTheme.System, themeService.CurrentTheme);
        Assert.True(vm.ShowStatusBar);
        Assert.False(vm.ConfirmBeforeExit);
        Assert.False(vm.MinimizeToTray);
        Assert.Equal(30, vm.AutoSaveIntervalSeconds);
        Assert.Equal("pl-PL", vm.SelectedLanguage);
        Assert.Equal("pl-PL", localizationService.CurrentCulture.Name);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("Przywrócono ustawienia domyślne.", vm.StatusFeedback);
    }

    [Fact]
    public async Task MainWindowViewModel_InitializesHomeSynchronizesSelectionAndReactsToSettingsChanges()
    {
        InMemoryUserSettingsService settingsService = new();
        using ServiceProvider provider = CreateMainWindowServiceProvider(settingsService);

        MainWindowViewModel mainVm = provider.GetRequiredService<MainWindowViewModel>();
        INavigationService navigationService = provider.GetRequiredService<INavigationService>();

        Assert.IsType<HomeViewModel>(mainVm.CurrentViewModel);
        Assert.Equal(typeof(HomeViewModel), mainVm.SelectedNavigationItem?.ViewModelType);
        Assert.True(mainVm.IsStatusBarVisible);
        Assert.True(mainVm.IsPaneOpen);
        Assert.False(mainVm.GoBackCommand.CanExecute(null));

        navigationService.NavigateTo<SettingsViewModel>();

        Assert.IsType<SettingsViewModel>(mainVm.CurrentViewModel);
        Assert.Equal(typeof(SettingsViewModel), mainVm.SelectedNavigationItem?.ViewModelType);
        Assert.Contains("Ustawienia", mainVm.StatusMessage, StringComparison.Ordinal);
        Assert.True(mainVm.GoBackCommand.CanExecute(null));

        await mainVm.GoBackCommand.ExecuteAsync(null);
        Assert.IsType<HomeViewModel>(mainVm.CurrentViewModel);
        Assert.False(mainVm.GoBackCommand.CanExecute(null));

        await settingsService.SaveAsync(settingsService.Current with { ShowStatusBar = false, IsNavigationPaneOpen = false });
        Assert.False(mainVm.IsStatusBarVisible);
        Assert.False(mainVm.IsPaneOpen);

        await settingsService.SaveAsync(settingsService.Current with { ShowStatusBar = true, IsNavigationPaneOpen = true });
        Assert.True(mainVm.IsStatusBarVisible);
        Assert.True(mainVm.IsPaneOpen);
    }

    [Fact]
    public void MainWindowViewModel_TogglePaneAndNotifications_UpdateStateAndInvokeCallbacks()
    {
        InMemoryUserSettingsService settingsService = new();
        using ServiceProvider provider = CreateMainWindowServiceProvider(settingsService);

        MainWindowViewModel mainVm = provider.GetRequiredService<MainWindowViewModel>();

        Assert.True(mainVm.IsPaneOpen);
        mainVm.TogglePaneCommand.Execute(null);
        Assert.False(mainVm.IsPaneOpen);
        Assert.False(settingsService.Current.IsNavigationPaneOpen);

        bool actionExecuted = false;
        NotificationMessage msg = mainVm.NotificationService.ShowInfo("Hi", "Body", "Act", () => actionExecuted = true);
        Assert.Single(mainVm.NotificationService.Notifications);

        mainVm.ExecuteNotificationActionCommand.Execute(msg);
        Assert.True(actionExecuted);
        Assert.Empty(mainVm.NotificationService.Notifications);

        NotificationMessage msg2 = mainVm.NotificationService.ShowWarning("Warn", "Details");
        Assert.Single(mainVm.NotificationService.Notifications);
        mainVm.DismissNotificationCommand.Execute(msg2);
        Assert.Empty(mainVm.NotificationService.Notifications);
    }

    [Fact]
    public void MainWindowViewModel_LanguageSwitch_UpdatesNavigationLabelsAndStatusMessage()
    {
        using ServiceProvider provider = CreateMainWindowServiceProvider();

        MainWindowViewModel mainVm = provider.GetRequiredService<MainWindowViewModel>();
        ILocalizationService localizationService = provider.GetRequiredService<ILocalizationService>();

        Assert.Equal(["Start", "Obszar roboczy", "Diagnostyka", "Ustawienia"], mainVm.NavigationItems.Select(item => item.Label));
        Assert.Equal("Widok: Start  •  Motyw: Systemowy", mainVm.StatusMessage);

        localizationService.SetLanguage("en-US");

        Assert.Equal(["Home", "Workspace", "Diagnostics", "Settings"], mainVm.NavigationItems.Select(item => item.Label));
        Assert.Equal("View: Home  •  Theme: System", mainVm.StatusMessage);
    }

    [Fact]
    public async Task MainWindowViewModel_CommandPaletteAndMinimizeToTray_WorkAsExpected()
    {
        InMemoryUserSettingsService settingsService = new();
        using ServiceProvider provider = CreateMainWindowServiceProvider(settingsService);

        MainWindowViewModel mainVm = provider.GetRequiredService<MainWindowViewModel>();
        Assert.False(mainVm.MinimizeToTray);

        await settingsService.SaveAsync(settingsService.Current with { MinimizeToTray = true });
        Assert.True(mainVm.MinimizeToTray);

        mainVm.ToggleCommandPaletteCommand.Execute(null);
        Assert.True(mainVm.IsCommandPaletteOpen);
        Assert.True(mainVm.HasFilteredCommands);

        mainVm.CommandPaletteQuery = "Ctrl+,";
        CommandPaletteItem settingsCmd = Assert.Single(mainVm.FilteredCommands);
        Assert.Equal("nav.settings", settingsCmd.Id);

        mainVm.ExecuteCommandPaletteItemCommand.Execute(settingsCmd);
        Assert.False(mainVm.IsCommandPaletteOpen);
        Assert.IsType<SettingsViewModel>(mainVm.CurrentViewModel);
    }

    [Fact]
    public async Task MainWindowViewModel_NavigateByIndexCommand_NavigatesToValidIndicesAndIgnoresInvalid()
    {
        using ServiceProvider provider = CreateMainWindowServiceProvider();
        MainWindowViewModel mainVm = provider.GetRequiredService<MainWindowViewModel>();

        Assert.IsType<HomeViewModel>(mainVm.CurrentViewModel);

        await mainVm.NavigateByIndexCommand.ExecuteAsync("1");
        Assert.IsType<WorkspaceViewModel>(mainVm.CurrentViewModel);

        await mainVm.NavigateByIndexCommand.ExecuteAsync("2");
        Assert.IsType<DiagnosticsViewModel>(mainVm.CurrentViewModel);

        await mainVm.NavigateByIndexCommand.ExecuteAsync("0");
        Assert.IsType<HomeViewModel>(mainVm.CurrentViewModel);

        await mainVm.NavigateByIndexCommand.ExecuteAsync("99");
        await mainVm.NavigateByIndexCommand.ExecuteAsync("-1");
        await mainVm.NavigateByIndexCommand.ExecuteAsync("invalid");
        Assert.IsType<HomeViewModel>(mainVm.CurrentViewModel);
    }

    [Fact]
    public void SettingsViewModel_OpenDiagnosticsAndLogsFolder_InvokeNavigationAndShell()
    {
        using ServiceProvider provider = CreateMainWindowServiceProvider();
        SettingsViewModel settingsVm = provider.GetRequiredService<SettingsViewModel>();
        MainWindowViewModel mainVm = provider.GetRequiredService<MainWindowViewModel>();

        settingsVm.OpenDiagnosticsCommand.Execute(null);
        Assert.IsType<DiagnosticsViewModel>(mainVm.CurrentViewModel);
    }

    [Theory]
    [InlineData(false, DialogResult.No, false, 0)]
    [InlineData(true, DialogResult.Yes, false, 1)]
    [InlineData(true, DialogResult.No, true, 1)]
    [InlineData(true, DialogResult.Cancel, true, 1)]
    public void MainWindowViewModel_ConfirmExitCommand_HonorsConfirmBeforeExitSetting(
        bool confirmBeforeExit,
        DialogResult dialogResult,
        bool expectedCancel,
        int expectedDialogCalls)
    {
        InMemoryUserSettingsService settingsService = new(new UserSettings { ConfirmBeforeExit = confirmBeforeExit });
        StubDialogService dialogService = new(dialogResult);
        using ServiceProvider provider = CreateMainWindowServiceProvider(settingsService, dialogService);

        MainWindowViewModel mainVm = provider.GetRequiredService<MainWindowViewModel>();
        CancelEventArgs cancelArgs = new();

        mainVm.ConfirmExitCommand.Execute(cancelArgs);

        Assert.Equal(expectedCancel, cancelArgs.Cancel);
        Assert.Equal(expectedDialogCalls, dialogService.ConfirmCallCount);
    }

    [Fact]
    public void DialogViewModel_HandlesDetailsCopyOpenLogsAndButtonSelection()
    {
        LocalizationService localizationService = new();
        localizationService.SetLanguage("en-US");

        string? copiedText = null;
        bool logsOpened = false;

        DialogViewModel vm = new(
            new DialogRequest
            {
                Title = "Error",
                Message = "Something went wrong",
                Severity = DialogSeverity.Error,
                Buttons = DialogButtons.YesNoCancel,
                Details = "StackTrace line 1",
                ShowOpenLogsButton = true
            },
            localizationService,
            text => copiedText = text,
            () => logsOpened = true);

        Assert.True(vm.HasDetails);
        Assert.True(vm.ShowYesButton);
        Assert.True(vm.ShowNoButton);
        Assert.True(vm.ShowCancelButton);
        Assert.False(vm.ShowOkButton);
        Assert.Equal("Copy details", vm.CopyDetailsButtonText);

        vm.CopyDetailsCommand.Execute(null);
        Assert.Equal("StackTrace line 1", copiedText);
        Assert.True(vm.IsDetailsCopied);
        Assert.Equal("Copied", vm.CopyDetailsButtonText);

        vm.OpenLogsFolderCommand.Execute(null);
        Assert.True(logsOpened);

        vm.YesCommand.Execute(null);
        Assert.Equal(DialogResult.Yes, vm.SelectedDialogResult);
    }
}
