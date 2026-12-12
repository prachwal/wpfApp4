using System.Collections.Frozen;
namespace WpfApp4.Modules;

/// <summary>Profiles of all loaded machine modules, collected when the modules are loaded.</summary>
public interface IMachineCatalog
{
    IReadOnlyList<MachinePresentation> Machines { get; }

    MachinePresentation? Find(string moduleId);
}

/// <summary>Immutable catalog built once from the loaded machine modules.</summary>
public sealed class MachineCatalog : IMachineCatalog
{
    private readonly FrozenDictionary<string, MachinePresentation> _byId;

    public MachineCatalog(IEnumerable<MachinePresentation> machines)
    {
        ArgumentNullException.ThrowIfNull(machines);
        MachinePresentation[] items = [.. machines];
        _byId = items.ToFrozenDictionary(m => m.Id, StringComparer.Ordinal);
        Machines = items;
    }

    public IReadOnlyList<MachinePresentation> Machines { get; }

    public MachinePresentation? Find(string moduleId) =>
        string.IsNullOrWhiteSpace(moduleId) ? null : _byId.GetValueOrDefault(moduleId);
}
