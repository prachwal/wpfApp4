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
    private readonly IViewModelResolver[] _resolvers;

    [ActivatorUtilitiesConstructor]
    public NavigationService(IServiceProvider serviceProvider, ILogger<NavigationService> logger, IEnumerable<IViewModelResolver>? resolvers = null)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _serviceProvider = serviceProvider;
        _logger = logger;
        _resolvers = resolvers?.ToArray() ?? [];
    }

    public NavigationService(IServiceProvider serviceProvider)
        : this(serviceProvider, NullLogger<NavigationService>.Instance)
    {
    }

    public ViewModelBase? CurrentViewModel { get; private set; }

    public bool CanGoBack => _backStack.Count > 0;

    public event EventHandler<ViewModelBase>? CurrentViewModelChanged;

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
        // An entry whose target no longer exists (a machine removed from the start page) cannot be gone back to.
        while (_backStack.TryPeek(out NavigationEntry? top) && !CanRestore(top))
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
        // A target asked for by type alone (shortcut, command palette) may be completed by a resolver:
        // a machine page becomes the first copy; one is added when there is none.
        IViewModelResolver? resolver = FindResolver(viewModelType, parameter);
        if (resolver is not null)
        {
            parameter = resolver.PrepareParameter(viewModelType, parameter);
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

        IViewModelResolver? resolver = FindResolver(viewModelType, parameter);
        ViewModelBase nextViewModel = resolver is not null
            ? resolver.Resolve(viewModelType, parameter)
            : (ViewModelBase)_serviceProvider.GetRequiredService(viewModelType);
        CurrentViewModel = nextViewModel;
        _currentEntry = new NavigationEntry(viewModelType, parameter);

        nextViewModel.OnNavigatedTo(parameter);

        OnPropertyChanged(nameof(CurrentViewModel));
        OnPropertyChanged(nameof(CanGoBack));
        CurrentViewModelChanged?.Invoke(this, nextViewModel);
        return true;
    }

    private IViewModelResolver? FindResolver(Type viewModelType, object? parameter) =>
        Array.Find(_resolvers, candidate => candidate.CanResolve(viewModelType, parameter));

    private bool CanRestore(NavigationEntry entry)
    {
        if (entry.Parameter is null)
        {
            return true;
        }

        IViewModelResolver? resolver = FindResolver(entry.ViewModelType, entry.Parameter);
        return resolver?.CanRestore(entry.Parameter) ?? true;
    }

    private static void ValidateViewModelType(Type viewModelType)
    {
        if (!typeof(ViewModelBase).IsAssignableFrom(viewModelType))
        {
            throw new ArgumentException($"Type '{viewModelType.Name}' must inherit from {nameof(ViewModelBase)}.", nameof(viewModelType));
        }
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
