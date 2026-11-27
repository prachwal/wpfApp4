namespace WpfApp4.Modules;

/// <summary>
/// Describes a module view embedded as a tab inside the consolidated Home view (e.g. Workspace, Raster Display).
/// </summary>
public sealed record HomeTabDescriptor(
    string Id,
    string LabelKey,
    Type ViewModelType,
    int Order);
