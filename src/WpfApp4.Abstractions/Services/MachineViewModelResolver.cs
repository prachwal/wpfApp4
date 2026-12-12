using WpfApp4.ViewModels;

namespace WpfApp4.Services;

/// <summary>Resolves navigation targets that are start-page machine copies through their scoped view models.</summary>
public sealed class MachineViewModelResolver : IViewModelResolver
{
    private readonly MachineInstances _machines;

    public MachineViewModelResolver(MachineInstances machines)
    {
        ArgumentNullException.ThrowIfNull(machines);
        _machines = machines;
    }

    public bool CanResolve(Type viewModelType, object? parameter) =>
        parameter is MachineInstance || _machines.IsMachine(viewModelType);

    public object? PrepareParameter(Type viewModelType, object? parameter) =>
        parameter is MachineInstance ? parameter : _machines.FirstOrAdd(viewModelType);

    public ViewModelBase Resolve(Type viewModelType, object? parameter) =>
        _machines.Open((MachineInstance)parameter!);

    public bool CanRestore(object? parameter) =>
        parameter is not MachineInstance instance || _machines.Items.Contains(instance);
}
