namespace WpfApp4.Modules;

public sealed record ModuleNavigationDescriptor(
    string Id,
    string LabelKey,
    string Glyph,
    Type ViewModelType,
    int Order);
