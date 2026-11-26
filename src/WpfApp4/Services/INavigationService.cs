using WpfApp4.ViewModels;

namespace WpfApp4.Services;

public interface INavigationService
{
    ViewModelBase? CurrentViewModel { get; }

    event EventHandler<ViewModelBase>? CurrentViewModelChanged;

    void NavigateTo<TViewModel>() where TViewModel : ViewModelBase;

    void NavigateTo(Type viewModelType);
}
