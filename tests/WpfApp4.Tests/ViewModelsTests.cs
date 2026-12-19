using System.ComponentModel;
using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.Services.Modules;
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
        services.AddSingleton<IWindowFullscreenService, WindowFullscreenService>();

        IConfiguration moduleConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:Modules:Directory"] = "Modules",
                ["App:Modules:EnableAutoDiscovery"] = "true"
            })
            .Build();
        ModuleCatalog moduleCatalog = ModuleLoader.LoadModules(moduleConfig, NullLogger.Instance, AppContext.BaseDirectory);
        services.AddSingleton<IModuleCatalog>(moduleCatalog);

        foreach (IAppModule module in moduleCatalog.LoadedModules)
        {
            module.RegisterServices(services, moduleConfig);
        }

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
    public async Task MainWindowViewModel_InitializesHomeSynchronizesSelectionAndReactsToSettingsChanges()
    {
        InMemoryUserSettingsService settingsService = new();
        using ServiceProvider provider = CreateMainWindowServiceProvider(settingsService);

        MainWindowViewModel mainVm = provider.GetRequiredService<MainWindowViewModel>();
        INavigationService navigationService = provider.GetRequiredService<INavigationService>();

        Assert.Equal("WpfApp4.ViewModels.HomeViewModel", mainVm.CurrentViewModel?.GetType().FullName);
        Assert.Equal("WpfApp4.ViewModels.HomeViewModel", mainVm.SelectedNavigationItem?.ViewModelType.FullName);
        Assert.True(mainVm.IsStatusBarVisible);
        Assert.True(mainVm.IsPaneOpen);
        Assert.False(mainVm.GoBackCommand.CanExecute(null));

        Type settingsViewModelType = mainVm.NavigationItems.Single(item => item.LabelKey == "Nav_Settings").ViewModelType;
        await navigationService.NavigateToAsync(settingsViewModelType);

        Assert.Equal("WpfApp4.ViewModels.SettingsViewModel", mainVm.CurrentViewModel?.GetType().FullName);
        Assert.Equal(settingsViewModelType, mainVm.SelectedNavigationItem?.ViewModelType);
        Assert.Contains("Ustawienia", mainVm.StatusMessage, StringComparison.Ordinal);
        Assert.True(mainVm.GoBackCommand.CanExecute(null));

        await mainVm.GoBackCommand.ExecuteAsync(null);
        Assert.Equal("WpfApp4.ViewModels.HomeViewModel", mainVm.CurrentViewModel?.GetType().FullName);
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

        Assert.Equal(["Start", "Diagnostyka", "Commodore 64", "Amstrad CPC", "MSX", "MSX2", "ZX Spectrum", "Kaypro II/4", "Sinclair ZX80", "Atari 800/XL", "Sinclair ZX81", "Konsola CDP1802", "Konsola 6502", "Konsola 68000", "Apple I", "Apple II", "Atari ST", "Sinclair QL", "Apple IIe", "CP/M", "Macintosh Classic", "TRS-80 Model I", "Sega Mega Drive", "VIC-20", "Apple Lisa", "Commodore Plus/4", "Commodore Amiga 500", "Commodore 128", "Nintendo Game Boy", "Nintendo Entertainment System", "Commodore PET", "Obrazy nośników", "Sharp X68000", "ColecoVision", "IBM PC", "Sega SG-1000 / SC-3000", "Atari 5200", "COSMAC VIP", "Pracownia CPU", "Sega Master System / Game Gear", "Odtwarzacz muzyki", "Tester AdLib", "TRS-80 Color Computer / Dragon 32", "Spectravideo SVI", "Acorn Atom", "VTech CreatiVision", "Sord M5", "Tatung Einstein", "Memotech MTX 500 / 512", "Acorn BBC Micro", "Tangerine Oric", "Ustawienia"], mainVm.NavigationItems.Select(item => item.Label));
        Assert.Equal("Widok: Start  •  Motyw: Systemowy", mainVm.StatusMessage);

        localizationService.SetLanguage("en-US");

        Assert.Equal(["Home", "Diagnostics", "Commodore 64", "Amstrad CPC", "MSX", "MSX2", "ZX Spectrum", "Kaypro II/4", "Sinclair ZX80", "Atari 800/XL", "Sinclair ZX81", "CDP1802 Console", "6502 Console", "68000 Console", "Apple I", "Apple II", "Atari ST", "Sinclair QL", "Apple IIe", "CP/M", "Macintosh Classic", "TRS-80 Model I", "Sega Mega Drive", "VIC-20", "Apple Lisa", "Commodore Plus/4", "Commodore Amiga 500", "Commodore 128", "Nintendo Game Boy", "Nintendo Entertainment System", "Commodore PET", "Media Explorer", "Sharp X68000", "ColecoVision", "IBM PC", "Sega SG-1000 / SC-3000", "Atari 5200", "COSMAC VIP", "CPU Workbench", "Sega Master System / Game Gear", "Music Player", "AdLib tester", "TRS-80 Color Computer / Dragon 32", "Spectravideo SVI", "Acorn Atom", "VTech CreatiVision", "Sord M5", "Tatung Einstein", "Memotech MTX 500 / 512", "Acorn BBC Micro", "Tangerine Oric", "Settings"], mainVm.NavigationItems.Select(item => item.Label));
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
        Assert.Equal("WpfApp4.ViewModels.SettingsViewModel", mainVm.CurrentViewModel?.GetType().FullName);
    }

    [Fact]
    public async Task MainWindowViewModel_NavigateByIndexCommand_NavigatesToValidIndicesAndIgnoresInvalid()
    {
        using ServiceProvider provider = CreateMainWindowServiceProvider();
        MainWindowViewModel mainVm = provider.GetRequiredService<MainWindowViewModel>();

        Assert.Equal("WpfApp4.ViewModels.HomeViewModel", mainVm.CurrentViewModel?.GetType().FullName);

        await mainVm.NavigateByIndexCommand.ExecuteAsync("1");
        Assert.Equal("WpfApp4.ViewModels.DiagnosticsViewModel", mainVm.CurrentViewModel?.GetType().FullName);

        await mainVm.NavigateByIndexCommand.ExecuteAsync("2");
        Assert.Equal("WpfApp4.ViewModels.EmulatorViewModel", mainVm.CurrentViewModel?.GetType().FullName);

        await mainVm.NavigateByIndexCommand.ExecuteAsync("0");
        Assert.Equal("WpfApp4.ViewModels.HomeViewModel", mainVm.CurrentViewModel?.GetType().FullName);

        await mainVm.NavigateByIndexCommand.ExecuteAsync("99");
        await mainVm.NavigateByIndexCommand.ExecuteAsync("-1");
        await mainVm.NavigateByIndexCommand.ExecuteAsync("invalid");
        Assert.Equal("WpfApp4.ViewModels.HomeViewModel", mainVm.CurrentViewModel?.GetType().FullName);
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
