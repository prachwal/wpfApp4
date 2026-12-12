using WpfApp4.ViewModels;

namespace WpfApp4.Services;

/// <summary>
/// Turns a navigation target into a view model. Lets a domain (for example the machine
/// copies on the start page) own its own resolution without the navigation service
/// knowing about it.
/// </summary>
public interface IViewModelResolver
{
    /// <summary>True when this resolver owns the navigation target.</summary>
    bool CanResolve(Type viewModelType, object? parameter);

    /// <summary>Completes a partial target; a machine asked for by type alone picks the first copy.</summary>
    object? PrepareParameter(Type viewModelType, object? parameter);

    /// <summary>Returns the view model for the (already prepared) target.</summary>
    ViewModelBase Resolve(Type viewModelType, object? parameter);

    /// <summary>False when a back-stack entry can no longer be restored, for example a removed machine copy.</summary>
    bool CanRestore(object? parameter) => true;
}
