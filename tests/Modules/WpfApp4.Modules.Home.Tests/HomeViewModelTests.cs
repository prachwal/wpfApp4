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

        public int NavigatedToCount { get; private set; }

        public int NavigatedFromCount { get; private set; }

        public override void OnNavigatedTo() => NavigatedToCount++;

        public override void OnNavigatedFrom() => NavigatedFromCount++;
    }

    private sealed class StubRasterDisplayTargetViewModel : ViewModelBase
    {
        public override string Title => "Raster Display";

        public int NavigatedToCount { get; private set; }

        public int NavigatedFromCount { get; private set; }

        public override void OnNavigatedTo() => NavigatedToCount++;

        public override void OnNavigatedFrom() => NavigatedFromCount++;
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
            ["Home_TabOverview"] = "Start",
            ["Home_ClickCountFormat"] = "Licznik kliknięć: {0}",
            ["Nav_Workspace"] = "Obszar roboczy",
            ["Nav_RasterDisplay"] = "Ekran rastrowy",
            ["Nav_Emulator"] = "Commodore 64",
            ["Nav_Media"] = "Obrazy nośników"
        };

        private static readonly Dictionary<string, string> EnglishStrings = new(StringComparer.Ordinal)
        {
            ["Home_Title"] = "Home",
            ["Home_TabOverview"] = "Start",
            ["Home_ClickCountFormat"] = "Click count: {0}",
            ["Nav_Workspace"] = "Workspace",
            ["Nav_RasterDisplay"] = "Raster Display",
            ["Nav_Emulator"] = "Commodore 64",
            ["Nav_Media"] = "Media Explorer"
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

    [Fact]
    public void HomeViewModel_Tabs_IncludeOverviewAndOrderedDescriptors()
    {
        ServiceCollection services = new();
        services.AddSingleton<StubWorkspaceTargetViewModel>();
        services.AddSingleton<StubRasterDisplayTargetViewModel>();
        using ServiceProvider provider = services.BuildServiceProvider();

        HomeTabDescriptor[] descriptors =
        [
            new("raster-display", "Nav_RasterDisplay", typeof(StubRasterDisplayTargetViewModel), 20),
            new("workspace", "Nav_Workspace", typeof(StubWorkspaceTargetViewModel), 10)
        ];

        HomeViewModel vm = new(
            new StubNavigationService(),
            new StubVersionProvider("0.0.1"),
            new StubLocalizationService(),
            new StubModuleCatalog(),
            Options.Create(new AppOptions { ApplicationTitle = "WpfApp4" }),
            provider,
            descriptors);

        Assert.Equal(["overview", "workspace", "raster-display"], vm.Tabs.Select(t => t.Id));
        Assert.True(vm.Tabs[0].IsOverview);
        Assert.False(vm.Tabs[1].IsOverview);
        Assert.False(vm.Tabs[2].IsOverview);
        Assert.Same(vm.Tabs[0], vm.SelectedTab);
        Assert.Equal("Obszar roboczy", vm.Tabs[1].Header);
        Assert.Equal("Ekran rastrowy", vm.Tabs[2].Header);
    }

    [Fact]
    public void HomeViewModel_OnNavigatedToWithTabIdAndTabSwitching_ForwardsLifecycle()
    {
        ServiceCollection services = new();
        services.AddSingleton<StubWorkspaceTargetViewModel>();
        services.AddSingleton<StubRasterDisplayTargetViewModel>();
        using ServiceProvider provider = services.BuildServiceProvider();

        StubWorkspaceTargetViewModel workspaceVm = provider.GetRequiredService<StubWorkspaceTargetViewModel>();
        StubRasterDisplayTargetViewModel rasterVm = provider.GetRequiredService<StubRasterDisplayTargetViewModel>();

        HomeTabDescriptor[] descriptors =
        [
            new("workspace", "Nav_Workspace", typeof(StubWorkspaceTargetViewModel), 10),
            new("raster-display", "Nav_RasterDisplay", typeof(StubRasterDisplayTargetViewModel), 20)
        ];

        HomeViewModel vm = new(
            new StubNavigationService(),
            new StubVersionProvider("0.0.1"),
            new StubLocalizationService(),
            new StubModuleCatalog(),
            Options.Create(new AppOptions { ApplicationTitle = "WpfApp4" }),
            provider,
            descriptors);

        vm.OnNavigatedTo("workspace");

        Assert.Equal("workspace", vm.SelectedTab?.Id);
        Assert.Same(workspaceVm, vm.SelectedTab?.Content);
        Assert.Equal(1, workspaceVm.NavigatedToCount);
        Assert.Equal(0, workspaceVm.NavigatedFromCount);

        vm.SelectedTab = vm.Tabs.Single(t => t.Id == "raster-display");

        Assert.Equal(1, workspaceVm.NavigatedFromCount);
        Assert.Same(rasterVm, vm.SelectedTab?.Content);
        Assert.Equal(1, rasterVm.NavigatedToCount);
        Assert.Equal(0, rasterVm.NavigatedFromCount);

        vm.OnNavigatedFrom();

        Assert.Equal(1, rasterVm.NavigatedFromCount);

        vm.OnNavigatedTo(null);

        Assert.Equal(2, rasterVm.NavigatedToCount);
    }

    [Fact]
    public async Task HomeViewModel_OpenWorkspaceCommand_SwitchesTabWhenEmbedded()
    {
        ServiceCollection services = new();
        services.AddSingleton<StubWorkspaceTargetViewModel>();
        using ServiceProvider provider = services.BuildServiceProvider();

        StubNavigationService nav = new();
        HomeViewModel vm = new(
            nav,
            new StubVersionProvider("0.0.1"),
            new StubLocalizationService(),
            new StubModuleCatalog(),
            Options.Create(new AppOptions { ApplicationTitle = "WpfApp4" }),
            provider,
            [new HomeTabDescriptor("workspace", "Nav_Workspace", typeof(StubWorkspaceTargetViewModel), 10)]);

        Assert.True(vm.IsWorkspaceAvailable);
        Assert.True(vm.OpenWorkspaceCommand.CanExecute(null));

        await vm.OpenWorkspaceCommand.ExecuteAsync(null);

        Assert.Equal("workspace", vm.SelectedTab?.Id);
        Assert.Null(nav.LastNavigatedViewModelType);
    }

    [Fact]
    public async Task HomeViewModel_LaunchTiles_PopulateAndRefreshOnLanguageChanged()
    {
        StubNavigationService nav = new();
        StubLocalizationService loc = new();
        StubModuleCatalog catalog = new(
            new StubAppModule("emulator", "Emulator", 55, typeof(StubWorkspaceTargetViewModel)),
            new StubAppModule("media", "Media", 70, typeof(StubSettingsTargetViewModel)));

        HomeViewModel vm = new(
            nav,
            new StubVersionProvider("0.0.1"),
            loc,
            catalog,
            Options.Create(new AppOptions { ApplicationTitle = "WpfApp4" }));

        HomeLaunchTile emulatorTile = Assert.Single(vm.EmulatorTiles);
        Assert.Equal("emulator", emulatorTile.ModuleId);
        Assert.True(emulatorTile.IsEmulator);
        Assert.Equal("Commodore 64", emulatorTile.Title);

        HomeLaunchTile toolTile = Assert.Single(vm.ToolTiles);
        Assert.Equal("media", toolTile.ModuleId);
        Assert.False(toolTile.IsEmulator);
        Assert.Equal("Obrazy nośników", toolTile.Title);

        loc.SetLanguage("en-US");
        Assert.Equal("Media Explorer", Assert.Single(vm.ToolTiles).Title);

        await vm.OpenModuleCommand.ExecuteAsync("media");
        Assert.Equal(typeof(StubSettingsTargetViewModel), nav.LastNavigatedViewModelType);
    }
}
