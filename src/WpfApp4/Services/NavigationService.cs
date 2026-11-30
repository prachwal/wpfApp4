using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.ViewModels;

namespace WpfApp4.Services;

public sealed partial class NavigationService : ObservableObject, INavigationService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<NavigationService> _logger;
    private readonly Stack<NavigationEntry> _backStack = new();
    private NavigationEntry? _currentEntry;
    private readonly MachineInstances? _machines;

    [ActivatorUtilitiesConstructor]
    public NavigationService(IServiceProvider serviceProvider, ILogger<NavigationService> logger, MachineInstances? machines = null)
    {
        _machines = machines;
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public NavigationService(IServiceProvider serviceProvider)
        : this(serviceProvider, NullLogger<NavigationService>.Instance)
    {
    }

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
        // A machine removed from the start page cannot be gone back to.
        while (_backStack.TryPeek(out NavigationEntry? top)
            && top.Parameter is MachineInstance removed && _machines?.Items.Contains(removed) != true)
        {
            _ = _backStack.Pop();
        }

        if (_backStack.Count == 0)
        {
            OnPropertyChanged(nameof(CanGoBack));
            return false;
        }

        if (CurrentViewModel is IConfirmNavigation confirmNavigation)
        {
            bool canLeave = await confirmNavigation.CanNavigateFromAsync().ConfigureAwait(true);
            if (!canLeave)
            {
                LogBackNavigationCancelled(_logger, CurrentViewModel.GetType().Name);
                return false;
            }
        }

        NavigationEntry previous = _backStack.Pop();
        bool navigated = NavigateDirect(previous.ViewModelType, previous.Parameter, pushToBackStack: false);
        OnPropertyChanged(nameof(CanGoBack));
        if (navigated)
        {
            LogNavigatedBack(_logger, previous.ViewModelType.Name);
        }

        return navigated;
    }

    private async Task<bool> NavigateToCoreAsync(Type viewModelType, object? parameter, bool pushToBackStack)
    {
        // A machine page asked for by type alone (shortcut, command palette) is the first copy; one is added when there is none.
        if (parameter is not MachineInstance && _machines?.IsMachine(viewModelType) == true)
        {
            parameter = _machines.FirstOrAdd(viewModelType);
        }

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
                LogNavigationCancelled(_logger, CurrentViewModel.GetType().Name, viewModelType.Name);
                return false;
            }
        }

        bool navigated = NavigateDirect(viewModelType, parameter, pushToBackStack);
        if (navigated)
        {
            LogNavigated(_logger, viewModelType.Name);
        }

        return navigated;
    }

    private bool NavigateDirect(Type viewModelType, object? parameter, bool pushToBackStack)
    {
        if (pushToBackStack && _currentEntry is not null)
        {
            _backStack.Push(_currentEntry);
        }

        CurrentViewModel?.OnNavigatedFrom();

        ViewModelBase nextViewModel = parameter is MachineInstance machine && _machines is not null
            ? _machines.Open(machine)
            : (ViewModelBase)_serviceProvider.GetRequiredService(viewModelType);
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

    [LoggerMessage(Level = LogLevel.Debug, Message = "Navigated to '{ViewModelName}'.")]
    private static partial void LogNavigated(ILogger logger, string viewModelName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Navigated back to '{ViewModelName}'.")]
    private static partial void LogNavigatedBack(ILogger logger, string viewModelName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Navigation from '{CurrentViewModel}' to '{TargetViewModel}' was cancelled.")]
    private static partial void LogNavigationCancelled(ILogger logger, string currentViewModel, string targetViewModel);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Back navigation from '{CurrentViewModel}' was cancelled.")]
    private static partial void LogBackNavigationCancelled(ILogger logger, string currentViewModel);

    private sealed record NavigationEntry(Type ViewModelType, object? Parameter);
}
