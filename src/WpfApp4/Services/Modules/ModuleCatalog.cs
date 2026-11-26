using WpfApp4.Modules;

namespace WpfApp4.Services.Modules;

public sealed class ModuleCatalog : IModuleCatalog
{
    public static ModuleCatalog Empty { get; } = new([], []);

    public ModuleCatalog(IReadOnlyList<IAppModule> loadedModules, IReadOnlyList<LoadedModuleInfo> entries)
    {
        ArgumentNullException.ThrowIfNull(loadedModules);
        ArgumentNullException.ThrowIfNull(entries);

        LoadedModules = loadedModules;
        Entries = entries;
    }

    public IReadOnlyList<IAppModule> LoadedModules { get; }

    public IReadOnlyList<LoadedModuleInfo> Entries { get; }

    public bool IsModuleLoaded(string moduleId)
    {
        if (string.IsNullOrWhiteSpace(moduleId))
        {
            return false;
        }

        return LoadedModules.Any(module => string.Equals(module.Id, moduleId, StringComparison.OrdinalIgnoreCase));
    }

    public IAppModule? GetModule(string moduleId)
    {
        if (string.IsNullOrWhiteSpace(moduleId))
        {
            return null;
        }

        return LoadedModules.FirstOrDefault(
            module => string.Equals(module.Id, moduleId, StringComparison.OrdinalIgnoreCase));
    }
}
