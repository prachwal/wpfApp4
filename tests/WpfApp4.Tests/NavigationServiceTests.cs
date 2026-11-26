using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Tests;

public sealed class NavigationServiceTests
{
    private sealed class FirstViewModel : ViewModelBase
    {
        public override string Title => "First";
        public int NavigatedToCount { get; private set; }
        public int NavigatedFromCount { get; private set; }
        public object? LastParameter { get; private set; }

        public override void OnNavigatedTo() => NavigatedToCount++;

        public override void OnNavigatedTo(object? parameter)
        {
            LastParameter = parameter;
            base.OnNavigatedTo(parameter);
        }

        public override void OnNavigatedFrom() => NavigatedFromCount++;
    }

    private sealed class SecondViewModel : ViewModelBase
    {
        public override string Title => "Second";
        public int NavigatedToCount { get; private set; }
        public object? LastParameter { get; private set; }

        public override void OnNavigatedTo(object? parameter)
        {
            LastParameter = parameter;
            NavigatedToCount++;
        }
    }

    private sealed class ConfirmingViewModel : ViewModelBase, IConfirmNavigation
    {
        public override string Title => "Confirm";

        public bool AllowNavigation { get; set; }

        public Task<bool> CanNavigateFromAsync() => Task.FromResult(AllowNavigation);
    }

    [Fact]
    public void NavigateTo_ResolvesViewModelAndInvokesLifecycleHooks()
    {
        ServiceCollection services = new();
        services.AddSingleton<FirstViewModel>();
        services.AddSingleton<SecondViewModel>();
        using ServiceProvider provider = services.BuildServiceProvider();

        NavigationService navigationService = new(provider);
        List<ViewModelBase> changedHistory = [];
        navigationService.CurrentViewModelChanged += (_, vm) => changedHistory.Add(vm);

        navigationService.NavigateTo<FirstViewModel>();
        FirstViewModel first = provider.GetRequiredService<FirstViewModel>();

        Assert.Same(first, navigationService.CurrentViewModel);
        Assert.Equal(1, first.NavigatedToCount);
        Assert.Equal(0, first.NavigatedFromCount);
        Assert.False(navigationService.CanGoBack);

        navigationService.NavigateTo<SecondViewModel>();
        SecondViewModel second = provider.GetRequiredService<SecondViewModel>();

        Assert.Same(second, navigationService.CurrentViewModel);
        Assert.Equal(1, first.NavigatedFromCount);
        Assert.Equal(1, second.NavigatedToCount);
        Assert.Equal(2, changedHistory.Count);
        Assert.True(navigationService.CanGoBack);
    }

    [Fact]
    public void NavigateTo_SameViewModelType_DoesNotRetriggerNavigation()
    {
        ServiceCollection services = new();
        services.AddSingleton<FirstViewModel>();
        using ServiceProvider provider = services.BuildServiceProvider();

        NavigationService navigationService = new(provider);
        int eventCount = 0;
        navigationService.CurrentViewModelChanged += (_, _) => eventCount++;

        navigationService.NavigateTo<FirstViewModel>();
        navigationService.NavigateTo<FirstViewModel>();

        Assert.Equal(1, eventCount);
    }

    [Fact]
    public void NavigateTo_InvalidType_ThrowsArgumentException()
    {
        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        NavigationService navigationService = new(provider);

        Assert.Throws<ArgumentException>(() => navigationService.NavigateTo(typeof(string)));
    }

    [Fact]
    public async Task NavigateToAsync_AndGoBackAsync_PassesParametersAndRestoresHistory()
    {
        ServiceCollection services = new();
        services.AddSingleton<FirstViewModel>();
        services.AddSingleton<SecondViewModel>();
        using ServiceProvider provider = services.BuildServiceProvider();

        NavigationService navigationService = new(provider);

        Assert.False(await navigationService.GoBackAsync());
        Assert.False(navigationService.CanGoBack);

        Assert.True(await navigationService.NavigateToAsync<FirstViewModel>("param-1"));
        FirstViewModel first = provider.GetRequiredService<FirstViewModel>();
        Assert.Equal("param-1", first.LastParameter);
        Assert.False(navigationService.CanGoBack);

        Assert.True(await navigationService.NavigateToAsync<SecondViewModel>(42));
        SecondViewModel second = provider.GetRequiredService<SecondViewModel>();
        Assert.Equal(42, second.LastParameter);
        Assert.True(navigationService.CanGoBack);

        Assert.True(await navigationService.GoBackAsync());
        Assert.Same(first, navigationService.CurrentViewModel);
        Assert.Equal("param-1", first.LastParameter);
        Assert.Equal(2, first.NavigatedToCount);
        Assert.False(navigationService.CanGoBack);
    }

    [Fact]
    public async Task IConfirmNavigation_BlocksAndAllowsNavigationAndGoBack()
    {
        ServiceCollection services = new();
        services.AddSingleton<FirstViewModel>();
        services.AddSingleton<ConfirmingViewModel>();
        using ServiceProvider provider = services.BuildServiceProvider();

        NavigationService navigationService = new(provider);
        ConfirmingViewModel confirming = provider.GetRequiredService<ConfirmingViewModel>();

        await navigationService.NavigateToAsync<FirstViewModel>();
        await navigationService.NavigateToAsync<ConfirmingViewModel>();

        confirming.AllowNavigation = false;

        Assert.False(await navigationService.NavigateToAsync<FirstViewModel>());
        Assert.Same(confirming, navigationService.CurrentViewModel);

        Assert.False(await navigationService.GoBackAsync());
        Assert.Same(confirming, navigationService.CurrentViewModel);

        confirming.AllowNavigation = true;

        Assert.True(await navigationService.GoBackAsync());
        Assert.IsType<FirstViewModel>(navigationService.CurrentViewModel);
    }
}
