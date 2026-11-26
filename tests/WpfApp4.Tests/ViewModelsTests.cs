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
        Assert.False(vm.ResetCommand.CanExecute(null));

        vm.IncrementCommand.Execute(null);
        vm.IncrementCommand.Execute(null);

        Assert.Equal(2, vm.ClickCount);
        Assert.True(vm.ResetCommand.CanExecute(null));

        vm.ResetCommand.Execute(null);

        Assert.Equal(0, vm.ClickCount);
        Assert.False(vm.ResetCommand.CanExecute(null));
    }

    [Fact]
    public void WorkspaceViewModel_AddToggleRemoveAndClearCompleted_WorksAsExpected()
    {
        WorkspaceViewModel vm = new();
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
    public void SettingsViewModel_ChangingSelectedTheme_AppliesThemeViaService()
    {
        ThemeService themeService = new();
        IAppVersionProvider versionProvider = new StubVersionProvider("0.0.2");
        IOptions<AppOptions> options = Options.Create(new AppOptions());
        SettingsViewModel vm = new(themeService, versionProvider, options);

        Assert.Equal("0.0.2", vm.ApplicationVersion);
        Assert.Equal(AppTheme.System, vm.SelectedTheme);

        vm.SelectedTheme = AppTheme.Dark;
        Assert.Equal(AppTheme.Dark, themeService.CurrentTheme);

        themeService.ApplyTheme(AppTheme.Light);
        Assert.Equal(AppTheme.Light, vm.SelectedTheme);
    }

    [Fact]
    public void MainWindowViewModel_InitializesHomeAndSynchronizesSelection()
    {
        ServiceCollection services = new();
        services.AddSingleton(Options.Create(new AppOptions { ApplicationTitle = "WpfApp4" }));
        services.AddSingleton<IAppVersionProvider>(new StubVersionProvider("0.0.1"));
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

        navigationService.NavigateTo<SettingsViewModel>();

        Assert.IsType<SettingsViewModel>(mainVm.CurrentViewModel);
        Assert.Equal(typeof(SettingsViewModel), mainVm.SelectedNavigationItem?.ViewModelType);
        Assert.Contains("Ustawienia", mainVm.StatusMessage, StringComparison.Ordinal);
    }
}
