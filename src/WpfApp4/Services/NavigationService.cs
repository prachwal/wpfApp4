using Microsoft.Extensions.DependencyInjection;
using WpfApp4.ViewModels;

namespace WpfApp4.Services;

public sealed class NavigationService(IServiceProvider serviceProvider) : INavigationService
{
    private readonly IServiceProvider _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));

    public ViewModelBase? CurrentViewModel { get; private set; }

    public event EventHandler<ViewModelBase>? CurrentViewModelChanged;

    public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
    {
        NavigateTo(typeof(TViewModel));
    }

    public void NavigateTo(Type viewModelType)
    {
        ArgumentNullException.ThrowIfNull(viewModelType);

        if (!typeof(ViewModelBase).IsAssignableFrom(viewModelType))
        {
            throw new ArgumentException($"Type '{viewModelType.Name}' must inherit from {nameof(ViewModelBase)}.", nameof(viewModelType));
        }

        if (CurrentViewModel?.GetType() == viewModelType)
        {
            return;
        }

        CurrentViewModel?.OnNavigatedFrom();

        ViewModelBase nextViewModel = (ViewModelBase)_serviceProvider.GetRequiredService(viewModelType);
        CurrentViewModel = nextViewModel;
        nextViewModel.OnNavigatedTo();

        CurrentViewModelChanged?.Invoke(this, nextViewModel);
    }
}
