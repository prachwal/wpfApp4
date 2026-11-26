using Microsoft.Extensions.DependencyInjection;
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

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            Current = UserSettings.CreateDefault(defaultTheme);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }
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
        ServiceCollection services = new();
        services.AddSingleton<IAppVersionProvider>(new StubVersionProvider("0.0.1"));
        services.AddSingleton<IUserSettingsService>(new InMemoryUserSettingsService());
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton(Options.Create(new AppOptions { ApplicationTitle = "TestApp" }));
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<WorkspaceViewModel>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<SettingsViewModel>();
        using ServiceProvider provider = services.BuildServiceProvider();

        HomeViewModel vm = provider.GetRequiredService<HomeViewModel>();

        Assert.Equal("TestApp", vm.ApplicationTitle);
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
        WorkspaceViewModel vm = new(localizationService);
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
    public void WorkspaceViewModel_LanguageSwitch_UpdatesTitleAndSummary()
    {
        LocalizationService localizationService = new();
        WorkspaceViewModel vm = new(localizationService);

        Assert.Equal("Obszar roboczy", vm.Title);
        Assert.Equal("Ukończono 1 z 3 elementów", vm.SummaryText);

        localizationService.SetLanguage("en-US");

        Assert.Equal("Workspace", vm.Title);
        Assert.Equal("Completed 1 of 3 items", vm.SummaryText);
    }

    [Fact]
    public void SettingsViewModel_ChangingSelectedTheme_AppliesLivePreviewAndTracksDirtyState()
    {
        ThemeService themeService = new();
        InMemoryUserSettingsService settingsService = new();
        LocalizationService localizationService = new();
        IAppVersionProvider versionProvider = new StubVersionProvider("0.0.2");
        IOptions<AppOptions> options = Options.Create(new AppOptions());
        SettingsViewModel vm = new(themeService, settingsService, versionProvider, localizationService, options);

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
        SettingsViewModel vm = new(
            themeService,
            settingsService,
            new StubVersionProvider("1.0.0"),
            localizationService,
            Options.Create(new AppOptions()));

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
        SettingsViewModel vm = new(
            themeService,
            settingsService,
            new StubVersionProvider("1.0.0"),
            localizationService,
            Options.Create(new AppOptions()));

        vm.SelectedTheme = AppTheme.Dark;
        vm.ShowStatusBar = false;
        vm.ConfirmBeforeExit = true;
        vm.AutoSaveIntervalSeconds = 90;
        vm.SelectedLanguage = "en-US";

        Assert.True(vm.SaveCommand.CanExecute(null));
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(AppTheme.Dark, settingsService.Current.Theme);
        Assert.False(settingsService.Current.ShowStatusBar);
        Assert.True(settingsService.Current.ConfirmBeforeExit);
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
            AutoSaveIntervalSeconds = 45,
            Language = "pl-PL"
        };
        InMemoryUserSettingsService settingsService = new(saved);
        LocalizationService localizationService = new();
        SettingsViewModel vm = new(
            themeService,
            settingsService,
            new StubVersionProvider("1.0.0"),
            localizationService,
            Options.Create(new AppOptions()));

        vm.SelectedTheme = AppTheme.Dark;
        vm.ShowStatusBar = false;
        vm.ConfirmBeforeExit = true;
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
            AutoSaveIntervalSeconds = 180,
            Language = "en-US"
        };
        InMemoryUserSettingsService settingsService = new(initial, defaultTheme: AppTheme.System);
        LocalizationService localizationService = new();
        localizationService.SetLanguage(initial.Language);
        SettingsViewModel vm = new(
            themeService,
            settingsService,
            new StubVersionProvider("1.0.0"),
            localizationService,
            Options.Create(new AppOptions()));

        await vm.ResetDefaultsCommand.ExecuteAsync(null);

        Assert.Equal(AppTheme.System, vm.SelectedTheme);
        Assert.Equal(AppTheme.System, themeService.CurrentTheme);
        Assert.True(vm.ShowStatusBar);
        Assert.False(vm.ConfirmBeforeExit);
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
        ServiceCollection services = new();
        services.AddSingleton(Options.Create(new AppOptions { ApplicationTitle = "WpfApp4" }));
        services.AddSingleton<IAppVersionProvider>(new StubVersionProvider("0.0.1"));
        services.AddSingleton<IUserSettingsService>(settingsService);
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<WorkspaceViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainWindowViewModel>();
        using ServiceProvider provider = services.BuildServiceProvider();

        MainWindowViewModel mainVm = provider.GetRequiredService<MainWindowViewModel>();
        INavigationService navigationService = provider.GetRequiredService<INavigationService>();

        Assert.IsType<HomeViewModel>(mainVm.CurrentViewModel);
        Assert.Equal(typeof(HomeViewModel), mainVm.SelectedNavigationItem?.ViewModelType);
        Assert.True(mainVm.IsStatusBarVisible);

        navigationService.NavigateTo<SettingsViewModel>();

        Assert.IsType<SettingsViewModel>(mainVm.CurrentViewModel);
        Assert.Equal(typeof(SettingsViewModel), mainVm.SelectedNavigationItem?.ViewModelType);
        Assert.Contains("Ustawienia", mainVm.StatusMessage, StringComparison.Ordinal);

        await settingsService.SaveAsync(settingsService.Current with { ShowStatusBar = false });
        Assert.False(mainVm.IsStatusBarVisible);

        await settingsService.SaveAsync(settingsService.Current with { ShowStatusBar = true });
        Assert.True(mainVm.IsStatusBarVisible);
    }

    [Fact]
    public void MainWindowViewModel_LanguageSwitch_UpdatesNavigationLabelsAndStatusMessage()
    {
        InMemoryUserSettingsService settingsService = new();
        ServiceCollection services = new();
        services.AddSingleton(Options.Create(new AppOptions { ApplicationTitle = "WpfApp4" }));
        services.AddSingleton<IAppVersionProvider>(new StubVersionProvider("0.0.1"));
        services.AddSingleton<IUserSettingsService>(settingsService);
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<WorkspaceViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainWindowViewModel>();
        using ServiceProvider provider = services.BuildServiceProvider();

        MainWindowViewModel mainVm = provider.GetRequiredService<MainWindowViewModel>();
        ILocalizationService localizationService = provider.GetRequiredService<ILocalizationService>();

        Assert.Equal(["Start", "Obszar roboczy", "Ustawienia"], mainVm.NavigationItems.Select(item => item.Label));
        Assert.Equal("Widok: Start  •  Motyw: Systemowy", mainVm.StatusMessage);

        localizationService.SetLanguage("en-US");

        Assert.Equal(["Home", "Workspace", "Settings"], mainVm.NavigationItems.Select(item => item.Label));
        Assert.Equal("View: Home  •  Theme: System", mainVm.StatusMessage);
    }
}
