namespace WpfApp4.Modules.Configurator.ViewModels;

/// <summary>A preset or saved profile of the library.</summary>
public sealed record ConfigProfileItem(string Id, string Name, string BoardName, bool BuiltIn)
{
    public string Display => $"{Name} ({BoardName})";
}
