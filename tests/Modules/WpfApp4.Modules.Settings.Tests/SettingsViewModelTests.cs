using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Settings.Tests;

public sealed class SettingsViewModelTests
{
    private sealed class StubDiagnosticsTargetViewModel : ViewModelBase
    {
        public override string Title => "Diagnostics";
    }

    private sealed class StubThemeService : IThemeService
    {
        public AppTheme CurrentTheme { get; private set; } = AppTheme.System;

        public event EventHandler<AppTheme>? ThemeChanged;

        public void ApplyTheme(AppTheme theme)
        {
            if (CurrentTheme == theme)
            {
                return;
            }

            CurrentTheme = theme;
            ThemeChanged?.Invoke(this, theme);
        }
    }

    private sealed class StubLocalizationService : ILocalizationService
    {
        private static readonly Dictionary<string, string> PolishStrings = new(StringComparer.Ordinal)
        {
            ["Settings_Title"] = "Ustawienia",
            ["Settings_AutoSaveValidationFormat"] = "Interwał autozapisu musi mieścić się w zakresie od {0} do {1} sekund.",
            ["Settings_SavedFeedback"] = "Zapisano ustawienia.",
            ["Settings_ResetFeedback"] = "Przywrócono ustawienia domyślne.",
            ["Theme_System"] = "Systemowy",
            ["Theme_Light"] = "Jasny",
            ["Theme_Dark"] = "Ciemny"
        };

        private static readonly Dictionary<string, string> EnglishStrings = new(StringComparer.Ordinal)
        {
            ["Settings_Title"] = "Settings",
            ["Settings_AutoSaveValidationFormat"] = "Auto-save interval must be between {0} and {1} seconds.",
            ["Settings_SavedFeedback"] = "Settings saved.",
            ["Settings_ResetFeedback"] = "Default settings restored.",
            ["Theme_System"] = "System",
            ["Theme_Light"] = "Light",
            ["Theme_Dark"] = "Dark"
        };

        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("pl-PL");

        public string this[string key] => GetString(key);

        public event PropertyChangedEventHandler? PropertyChanged;

        public event EventHandler<CultureInfo>? LanguageChanged;

        public string GetString(string key)
        {
            Dictionary<string, string> table = CurrentCulture.Name == "en-US" ? EnglishStrings : PolishStrings;
            return table.TryGetValue(key, out string? value) ? value : key;
        }

        public string Format(string key, params object[] args) =>
            string.Format(CurrentCulture, GetString(key), args);

        public string GetThemeDisplayName(AppTheme theme) => theme switch
        {
            AppTheme.System => GetString("Theme_System"),
            AppTheme.Light => GetString("Theme_Light"),
            AppTheme.Dark => GetString("Theme_Dark"),
            _ => GetString("Theme_System")
        };

        public void SetLanguage(string cultureName)
        {
            CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentCulture)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            LanguageChanged?.Invoke(this, CurrentCulture);
        }
    }

    private sealed class StubVersionProvider(string version) : IAppVersionProvider
    {
        public string InformationalVersion => version;

        public string FileVersion => $"{version}.0";
    }

    private sealed class InMemoryUserSettingsService(UserSettings? initial = null, AppTheme defaultTheme = AppTheme.System)
        : IUserSettingsService, IDisposable
    {
        private readonly SemaphoreSlim _gate = new(1, 1);

        public UserSettings Current { get; private set; } = initial ?? UserSettings.CreateDefault(defaultTheme);

        public string SettingsFilePath => @"C:\Temp\WpfApp4\settings.json";

        public event EventHandler<UserSettings>? SettingsChanged;

        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default)
        {
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }

        public async Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(settings);
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Current = settings;
                SettingsChanged?.Invoke(this, Current);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(updater);
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                UserSettings next = updater(Current);
                if (ReferenceEquals(next, Current))
                {
                    return Current;
                }

                Current = next;
                SettingsChanged?.Invoke(this, Current);
                return Current;
            }
            finally
            {
                _gate.Release();
            }
        }

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            Current = UserSettings.CreateDefault(defaultTheme);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }

        public void Dispose() => _gate.Dispose();
    }

    private sealed class StubShellService : IShellService
    {
        public bool OpenFolder(string folderPath) => true;

        public bool SelectFileInExplorer(string filePath) => true;

        public bool OpenUrl(string url) => true;
    }

    private sealed class StubNavigationService : INavigationService
    {
        public ViewModelBase? CurrentViewModel => null;

        public bool CanGoBack => false;

        public Type? LastNavigatedViewModelType { get; private set; }

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public event EventHandler<ViewModelBase>? CurrentViewModelChanged
        {
            add { }
            remove { }
        }

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase =>
            LastNavigatedViewModelType = typeof(TViewModel);

        public void NavigateTo(Type viewModelType) =>
            LastNavigatedViewModelType = viewModelType;

        public Task<bool> NavigateToAsync<TViewModel>(object? parameter = null) where TViewModel : ViewModelBase
        {
            LastNavigatedViewModelType = typeof(TViewModel);
            return Task.FromResult(true);
        }

        public Task<bool> NavigateToAsync(Type viewModelType, object? parameter = null)
        {
            LastNavigatedViewModelType = viewModelType;
            return Task.FromResult(true);
        }

        public Task<bool> GoBackAsync() => Task.FromResult(false);
    }

    private sealed class StubAppModule(string id, string name, int order, Type viewModelType) : IAppModule
    {
        public string Id => id;

        public string Name => name;

        public int Order => order;

        public void RegisterServices(IServiceCollection services, IConfiguration configuration)
        {
        }

        public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
            [new ModuleNavigationDescriptor(Id, $"Nav_{Name}", "\uE9D9", viewModelType, Order)];

        public IReadOnlyList<Uri> GetResourceDictionaryUris() => [];
    }

    private sealed class StubModuleCatalog(params IAppModule[] modules) : IModuleCatalog
    {
        public IReadOnlyList<IAppModule> LoadedModules { get; } = modules;

        public IReadOnlyList<LoadedModuleInfo> Entries { get; } =
            [.. modules.Select(m => new LoadedModuleInfo(m.Id, m.Name, string.Empty, IsLoaded: true))];

        public bool IsModuleLoaded(string moduleId) =>
            LoadedModules.Any(m => string.Equals(m.Id, moduleId, StringComparison.OrdinalIgnoreCase));

        public IAppModule? GetModule(string moduleId) =>
            LoadedModules.FirstOrDefault(m => string.Equals(m.Id, moduleId, StringComparison.OrdinalIgnoreCase));
    }

    private static SettingsViewModel CreateSettingsViewModel(
        IThemeService themeService,
        IUserSettingsService settingsService,
        ILocalizationService localizationService,
        string version = "1.0.0",
        IShellService? shellService = null,
        INavigationService? navigationService = null,
        IModuleCatalog? moduleCatalog = null) =>
        new(
            themeService,
            settingsService,
            new StubVersionProvider(version),
            localizationService,
            shellService ?? new StubShellService(),
            navigationService ?? new StubNavigationService(),
            moduleCatalog ?? new StubModuleCatalog(),
            Options.Create(new AppOptions()),
            NullLogger<SettingsViewModel>.Instance);

    [Fact]
    public void SettingsViewModel_ChangingSelectedTheme_AppliesLivePreviewAndTracksDirtyState()
    {
        StubThemeService themeService = new();
        using InMemoryUserSettingsService settingsService = new();
        StubLocalizationService localizationService = new();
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
        StubThemeService themeService = new();
        using InMemoryUserSettingsService settingsService = new();
        StubLocalizationService localizationService = new();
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
        StubThemeService themeService = new();
        using InMemoryUserSettingsService settingsService = new();
        StubLocalizationService localizationService = new();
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
        StubThemeService themeService = new();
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
        using InMemoryUserSettingsService settingsService = new(saved);
        StubLocalizationService localizationService = new();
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
        StubThemeService themeService = new();
        UserSettings initial = new()
        {
            Theme = AppTheme.Dark,
            ShowStatusBar = false,
            ConfirmBeforeExit = true,
            MinimizeToTray = true,
            AutoSaveIntervalSeconds = 180,
            Language = "en-US"
        };
        using InMemoryUserSettingsService settingsService = new(initial, defaultTheme: AppTheme.System);
        StubLocalizationService localizationService = new();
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
    public async Task SettingsViewModel_OpenDiagnosticsCommand_RespectsModuleAvailability()
    {
        StubNavigationService disabledNav = new();
        using InMemoryUserSettingsService disabledSettingsService = new();
        SettingsViewModel disabledSettings = CreateSettingsViewModel(
            new StubThemeService(),
            disabledSettingsService,
            new StubLocalizationService(),
            navigationService: disabledNav,
            moduleCatalog: new StubModuleCatalog());

        Assert.False(disabledSettings.IsDiagnosticsAvailable);
        Assert.False(disabledSettings.OpenDiagnosticsCommand.CanExecute(null));

        StubNavigationService enabledNav = new();
        using InMemoryUserSettingsService enabledSettingsService = new();
        StubModuleCatalog enabledCatalog = new(
            new StubAppModule("diagnostics", "Diagnostics", 50, typeof(StubDiagnosticsTargetViewModel)));
        SettingsViewModel enabledSettings = CreateSettingsViewModel(
            new StubThemeService(),
            enabledSettingsService,
            new StubLocalizationService(),
            navigationService: enabledNav,
            moduleCatalog: enabledCatalog);

        Assert.True(enabledSettings.IsDiagnosticsAvailable);
        Assert.True(enabledSettings.OpenDiagnosticsCommand.CanExecute(null));

        await enabledSettings.OpenDiagnosticsCommand.ExecuteAsync(null);
        Assert.Equal(typeof(StubDiagnosticsTargetViewModel), enabledNav.LastNavigatedViewModelType);
    }

    [Fact]
    public async Task SettingsViewModelSave_WhileAnotherUpdateIsInFlight_KeepsThatUpdate()
    {
        TimeSpan timeout = TimeSpan.FromSeconds(5);
        using InMemoryUserSettingsService settingsService = new();
        SettingsViewModel viewModel = CreateSettingsViewModel(
            new StubThemeService(),
            settingsService,
            new StubLocalizationService());
        viewModel.ConfirmBeforeExit = true;

        using ManualResetEventSlim updateStarted = new();
        using ManualResetEventSlim finishUpdate = new();
        Task otherUpdate = Task.Run(() => settingsService.UpdateAsync(current =>
        {
            updateStarted.Set();
            finishUpdate.Wait(timeout);
            return current with { IsNavigationPaneOpen = false };
        }));
        Assert.True(updateStarted.Wait(timeout));

        Task save = viewModel.SaveCommand.ExecuteAsync(null);
        finishUpdate.Set();
        await Task.WhenAll(otherUpdate, save).WaitAsync(timeout);

        Assert.True(settingsService.Current.ConfirmBeforeExit);
        Assert.False(settingsService.Current.IsNavigationPaneOpen);
        Assert.False(viewModel.HasUnsavedChanges);
    }
}
