using WpfApp4.Services;

namespace WpfApp4.Modules.Configurator.Services;

/// <summary>A machine copy whose board, cards and devices come from a configuration. <see cref="Open"/> creates the machine's view model when needed.</summary>
public sealed record ConfigurableMachine(string Key, string Name, Func<(IEmulatorRuntimeController Machine, IEmulatorConfigurationController Controller)> Open);

/// <summary>The machine copies the designer can edit (start page machines with <see cref="IEmulatorConfigurationController"/>).</summary>
public interface IConfigurableMachines
{
    IReadOnlyList<ConfigurableMachine> List();

    event Action? Changed;
}

/// <summary>Reads the start page copies from <see cref="MachineInstances"/>: the same copies MCP reaches with machineId.</summary>
public sealed class ConfigurableMachines : IConfigurableMachines, IDisposable
{
    private readonly MachineInstances? _instances;

    /// <summary>Without <see cref="MachineInstances"/> (a host that has no start page) the list is empty.</summary>
    public ConfigurableMachines(MachineInstances? instances = null)
    {
        _instances = instances;
        if (_instances is not null)
        {
            _instances.Changed += OnChanged;
        }
    }

    public event Action? Changed;

    public IReadOnlyList<ConfigurableMachine> List() => _instances is not { } instances ? [] :
    [
        .. instances.Items
            .Where(item => typeof(IEmulatorConfigurationController).IsAssignableFrom(item.Machine.ViewModelType))
            .Select(item =>
            {
                string key = item.WithNumber(item.ModuleId);
                return new ConfigurableMachine(key, key, () =>
                {
                    object viewModel = instances.Open(item);
                    return ((IEmulatorRuntimeController)viewModel, (IEmulatorConfigurationController)viewModel);
                });
            }),
    ];

    public void Dispose()
    {
        if (_instances is not null)
        {
            _instances.Changed -= OnChanged;
        }
    }

    private void OnChanged() => Changed?.Invoke();
}
