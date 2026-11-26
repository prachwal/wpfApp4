namespace WpfApp4.Modules;

public interface IModuleCatalog
{
    IReadOnlyList<IAppModule> LoadedModules { get; }

    IReadOnlyList<LoadedModuleInfo> Entries { get; }

    bool IsModuleLoaded(string moduleId);

    IAppModule? GetModule(string moduleId);
}
