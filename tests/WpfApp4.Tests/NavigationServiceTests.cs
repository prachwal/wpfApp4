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

        public override void OnNavigatedTo() => NavigatedToCount++;
        public override void OnNavigatedFrom() => NavigatedFromCount++;
    }

    private sealed class SecondViewModel : ViewModelBase
    {
        public override string Title => "Second";
        public int NavigatedToCount { get; private set; }

        public override void OnNavigatedTo() => NavigatedToCount++;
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

        navigationService.NavigateTo<SecondViewModel>();
        SecondViewModel second = provider.GetRequiredService<SecondViewModel>();

        Assert.Same(second, navigationService.CurrentViewModel);
        Assert.Equal(1, first.NavigatedFromCount);
        Assert.Equal(1, second.NavigatedToCount);
        Assert.Equal(2, changedHistory.Count);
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
}
