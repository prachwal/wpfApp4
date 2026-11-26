using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfApp4.ViewModels;

public abstract partial class ViewModelBase : ObservableObject
{
    public abstract string Title { get; }

    public virtual void OnNavigatedTo()
    {
    }

    public virtual void OnNavigatedFrom()
    {
    }
}
