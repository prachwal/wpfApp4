using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.ViewModels;

namespace WpfApp4.Services;

public sealed partial class NavigationService(IServiceProvider serviceProvider) : ObservableObject, INavigationService
{
    private readonly IServiceProvider _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
    private readonly Stack<NavigationEntry> _backStack = new();
    private NavigationEntry? _currentEntry;

    public ViewModelBase? CurrentViewModel { get; private set; }

    public bool CanGoBack => _backStack.Count > 0;

    public event EventHandler<ViewModelBase>? CurrentViewModelChanged;

    public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
    {
        NavigateTo(typeof(TViewModel));
    }

    public void NavigateTo(Type viewModelType)
    {
        ArgumentNullException.ThrowIfNull(viewModelType);
        ValidateViewModelType(viewModelType);

        Task<bool> task = NavigateToCoreAsync(viewModelType, parameter: null, pushToBackStack: true);
        if (task.IsCompleted)
        {
            task.GetAwaiter().GetResult();
        }
        else
        {
            _ = ObserveTaskAsync(task);
        }
    }

    public Task<bool> NavigateToAsync<TViewModel>(object? parameter = null) where TViewModel : ViewModelBase
    {
        return NavigateToAsync(typeof(TViewModel), parameter);
    }

    public Task<bool> NavigateToAsync(Type viewModelType, object? parameter = null)
    {
        ArgumentNullException.ThrowIfNull(viewModelType);
        ValidateViewModelType(viewModelType);

        return NavigateToCoreAsync(viewModelType, parameter, pushToBackStack: true);
    }

    public async Task<bool> GoBackAsync()
    {
        if (_backStack.Count == 0)
        {
            return false;
        }

        if (CurrentViewModel is IConfirmNavigation confirmNavigation)
        {
            bool canLeave = await confirmNavigation.CanNavigateFromAsync().ConfigureAwait(true);
            if (!canLeave)
            {
                return false;
            }
        }

        NavigationEntry previous = _backStack.Pop();
        bool navigated = NavigateDirect(previous.ViewModelType, previous.Parameter, pushToBackStack: false);
        OnPropertyChanged(nameof(CanGoBack));
        return navigated;
    }

    private async Task<bool> NavigateToCoreAsync(Type viewModelType, object? parameter, bool pushToBackStack)
    {
        if (_currentEntry is not null
            && _currentEntry.ViewModelType == viewModelType
            && Equals(_currentEntry.Parameter, parameter))
        {
            return false;
        }

        if (CurrentViewModel is IConfirmNavigation confirmNavigation)
        {
            bool canLeave = await confirmNavigation.CanNavigateFromAsync().ConfigureAwait(true);
            if (!canLeave)
            {
                return false;
            }
        }

        return NavigateDirect(viewModelType, parameter, pushToBackStack);
    }

    private bool NavigateDirect(Type viewModelType, object? parameter, bool pushToBackStack)
    {
        if (pushToBackStack && _currentEntry is not null)
        {
            _backStack.Push(_currentEntry);
        }

        CurrentViewModel?.OnNavigatedFrom();

        ViewModelBase nextViewModel = (ViewModelBase)_serviceProvider.GetRequiredService(viewModelType);
        CurrentViewModel = nextViewModel;
        _currentEntry = new NavigationEntry(viewModelType, parameter);

        nextViewModel.OnNavigatedTo(parameter);

        OnPropertyChanged(nameof(CurrentViewModel));
        OnPropertyChanged(nameof(CanGoBack));
        CurrentViewModelChanged?.Invoke(this, nextViewModel);
        return true;
    }

    private static void ValidateViewModelType(Type viewModelType)
    {
        if (!typeof(ViewModelBase).IsAssignableFrom(viewModelType))
        {
            throw new ArgumentException($"Type '{viewModelType.Name}' must inherit from {nameof(ViewModelBase)}.", nameof(viewModelType));
        }
    }

    private static async Task ObserveTaskAsync(Task<bool> task)
    {
        await task.ConfigureAwait(false);
    }

    private sealed record NavigationEntry(Type ViewModelType, object? Parameter);
}
