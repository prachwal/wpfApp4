using WpfApp4.Services;

namespace WpfApp4.Modules.Configurator.ViewModels;

/// <summary>A preset or saved profile of the library.</summary>
public sealed record ConfigProfileItem(string Id, string Name, string BoardName, ProfileOrigin Origin, string OriginBadge)
{
    public bool BuiltIn => Origin != ProfileOrigin.Custom;

    public bool IsCustom => Origin == ProfileOrigin.Custom;

    public bool IsModifiedBuiltIn => Origin == ProfileOrigin.ModifiedBuiltIn;

    public bool CanReset => Origin == ProfileOrigin.ModifiedBuiltIn;

    public bool CanDelete => Origin == ProfileOrigin.Custom;

    public string Display => $"{Name} ({BoardName})";
}
