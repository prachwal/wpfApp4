using System.ComponentModel;
using WpfApp4.ViewModels;

namespace WpfApp4.Services;

public interface INavigationService : INotifyPropertyChanged
{
    ViewModelBase? CurrentViewModel { get; }

    bool CanGoBack { get; }

    event EventHandler<ViewModelBase>? CurrentViewModelChanged;

    void NavigateTo<TViewModel>() where TViewModel : ViewModelBase;

    void NavigateTo(Type viewModelType);

    Task<bool> NavigateToAsync<TViewModel>(object? parameter = null) where TViewModel : ViewModelBase;

    Task<bool> NavigateToAsync(Type viewModelType, object? parameter = null);

    Task<bool> GoBackAsync();
}
