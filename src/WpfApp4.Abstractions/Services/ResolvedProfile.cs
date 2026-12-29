using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Services;

/// <summary>Origin of a resolved profile relative to a machine catalog's built-in presets.</summary>
public enum ProfileOrigin
{
    BuiltIn,
    ModifiedBuiltIn,
    Custom,
}

/// <summary>A profile resolved by merging a catalog's built-in presets with user files in <see cref="ConfigurationStore"/>.</summary>
public sealed record ResolvedProfile(MachineConfiguration Configuration, MachineConfiguration? BuiltInTemplate, ProfileOrigin Origin);
