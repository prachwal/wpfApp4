namespace WpfApp4.Configuration;

public sealed class ModulesOptions
{
    public string Directory { get; set; } = "Modules";

    public bool EnableAutoDiscovery { get; set; } = true;

    public List<ModuleEntryOptions> Entries { get; set; } = [];
}

public sealed class ModuleEntryOptions
{
    public string Id { get; set; } = string.Empty;

    public string? Assembly { get; set; }

    public bool Enabled { get; set; } = true;
}
