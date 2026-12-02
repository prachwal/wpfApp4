namespace WpfApp4.Services;

public sealed class ExpansionSet<THost>(THost host, IReadOnlyList<ExpansionDefinition<THost>> definitions,
    ILocalizationService localization, Action changed, Action? resetMachine = null)
{
    private readonly THost _host = host;
    private readonly IReadOnlyList<ExpansionDefinition<THost>> _definitions = definitions ?? throw new ArgumentNullException(nameof(definitions));
    private readonly ILocalizationService _localization = localization ?? throw new ArgumentNullException(nameof(localization));
    private readonly Action _changed = changed ?? throw new ArgumentNullException(nameof(changed));

    public IReadOnlyList<EmulatorExpansion> Expansions => [.. _definitions.Select(Describe)];

    public IReadOnlyList<string> CopyExpansionIds =>
        [.. _definitions.Where(d => d.Info.Scope == ExpansionScope.Copy).Select(d => d.Info.Id)];

    public bool Contains(string id) => Find(id) is not null;

    /// <summary>False for an unknown or unavailable id; raises <c>changed</c> only after a successful change.</summary>
    public bool SetAttached(string id, bool attached)
    {
        if (Find(id) is not { } definition || definition.UnavailableReasonKey?.Invoke(_host) is not null) return false;
        if (!definition.SetAttached(_host, attached)) return false;
        if (definition.Info.ResetsMachine) resetMachine?.Invoke(); // the only reset: device setters no longer reset
        _changed();
        return true;
    }

    private ExpansionDefinition<THost>? Find(string id) =>
        _definitions.FirstOrDefault(d => string.Equals(d.Info.Id, id, StringComparison.OrdinalIgnoreCase));

    private EmulatorExpansion Describe(ExpansionDefinition<THost> d)
    {
        string? reasonKey = d.UnavailableReasonKey?.Invoke(_host);
        string name = d.DisplayName?.Invoke(_host) ?? (d.Info.NameKey is { } key ? _localization.GetString(key) : d.Info.Name);
        return new(d.Info.Id, name, reasonKey is null, d.IsAttached(_host), reasonKey is null ? null : _localization.GetString(reasonKey));
    }
}
