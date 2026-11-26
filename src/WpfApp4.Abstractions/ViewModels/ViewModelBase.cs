using CommunityToolkit.Mvvm.ComponentModel;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public abstract partial class ViewModelBase : ObservableObject, INavigationAware
{
    public abstract string Title { get; }

    public virtual void OnNavigatedTo()
    {
    }

    public virtual void OnNavigatedTo(object? parameter)
    {
        OnNavigatedTo();
    }

    public virtual void OnNavigatedFrom()
    {
    }
}
