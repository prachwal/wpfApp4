using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Home.Tests;

public sealed class HomeViewModelTests
{
    private sealed class StubWorkspaceTargetViewModel : ViewModelBase
    {
        public override string Title => "Workspace";
    }

    private sealed class StubSettingsTargetViewModel : ViewModelBase
    {
        public override string Title => "Settings";
    }

    private sealed class StubVersionProvider(string version) : IAppVersionProvider
    {
        public string InformationalVersion => version;

        public string FileVersion => $"{version}.0";
    }

    private sealed class StubLocalizationService : ILocalizationService
    {
        private static readonly Dictionary<string, string> PolishStrings = new(StringComparer.Ordinal)
        {
            ["Home_Title"] = "Start",
            ["Home_ClickCountFormat"] = "Licznik kliknięć: {0}"
        };

        private static readonly Dictionary<string, string> EnglishStrings = new(StringComparer.Ordinal)
        {
            ["Home_Title"] = "Home",
            ["Home_ClickCountFormat"] = "Click count: {0}"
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

        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();

        public void SetLanguage(string cultureName)
        {
            CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentCulture)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            LanguageChanged?.Invoke(this, CurrentCulture);
        }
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
            [new ModuleNavigationDescriptor(Id, $"Nav_{Name}", "\uE80F", viewModelType, Order)];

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

    private static HomeViewModel CreateHomeViewModel(
        StubNavigationService? navigationService = null,
        IModuleCatalog? moduleCatalog = null) =>
        new(
            navigationService ?? new StubNavigationService(),
            new StubVersionProvider("0.0.1"),
            new StubLocalizationService(),
            moduleCatalog ?? new StubModuleCatalog(),
            Options.Create(new AppOptions { ApplicationTitle = "WpfApp4" }));

    [Fact]
    public void HomeViewModel_CounterCommands_UpdateStateAndCanExecute()
    {
        HomeViewModel vm = CreateHomeViewModel();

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
    public async Task HomeViewModel_OpenWorkspaceCommand_RespectsModuleAvailability()
    {
        StubNavigationService disabledNav = new();
        HomeViewModel disabledHome = CreateHomeViewModel(disabledNav, new StubModuleCatalog());

        Assert.False(disabledHome.IsWorkspaceAvailable);
        Assert.False(disabledHome.OpenWorkspaceCommand.CanExecute(null));

        StubNavigationService enabledNav = new();
        StubModuleCatalog enabledCatalog = new(
            new StubAppModule("workspace", "Workspace", 10, typeof(StubWorkspaceTargetViewModel)));
        HomeViewModel enabledHome = CreateHomeViewModel(enabledNav, enabledCatalog);

        Assert.True(enabledHome.IsWorkspaceAvailable);
        Assert.True(enabledHome.OpenWorkspaceCommand.CanExecute(null));

        await enabledHome.OpenWorkspaceCommand.ExecuteAsync(null);
        Assert.Equal(typeof(StubWorkspaceTargetViewModel), enabledNav.LastNavigatedViewModelType);
    }

    [Fact]
    public async Task HomeViewModel_OpenSettingsCommand_RespectsModuleAvailability()
    {
        StubNavigationService disabledNav = new();
        HomeViewModel disabledHome = CreateHomeViewModel(disabledNav, new StubModuleCatalog());

        Assert.False(disabledHome.IsSettingsAvailable);
        Assert.False(disabledHome.OpenSettingsCommand.CanExecute(null));

        StubNavigationService enabledNav = new();
        StubModuleCatalog enabledCatalog = new(
            new StubAppModule("settings", "Settings", 100, typeof(StubSettingsTargetViewModel)));
        HomeViewModel enabledHome = CreateHomeViewModel(enabledNav, enabledCatalog);

        Assert.True(enabledHome.IsSettingsAvailable);
        Assert.True(enabledHome.OpenSettingsCommand.CanExecute(null));

        await enabledHome.OpenSettingsCommand.ExecuteAsync(null);
        Assert.Equal(typeof(StubSettingsTargetViewModel), enabledNav.LastNavigatedViewModelType);
    }
}
