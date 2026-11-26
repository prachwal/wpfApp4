namespace WpfApp4.Modules;

public sealed record LoadedModuleInfo(
    string Id,
    string Name,
    string AssemblyPath,
    bool IsLoaded,
    string? ErrorMessage = null);
