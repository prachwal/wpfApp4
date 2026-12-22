using System.Windows.Threading;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>One of the fixed hardware profiles supported by a machine.</summary>
public sealed record FixedMachineProfile(string Id, string DisplayName, int? RamKb = null, long? ClockHz = null,
    IReadOnlyList<RomFileSpec>? RomFiles = null);

/// <summary>Configuration support for machines with their own display and lifecycle.</summary>
public abstract class ProfileConfiguredMachineViewModel : MachineViewModelBase, IEmulatorConfigurationController
{
    private readonly ILocalizationService _localization;
    private ConfigurationCatalog? _catalog;
    private MachineConfiguration? _configuration;
    private MachineConfiguration? _active;
    private bool _applying;

    protected ProfileConfiguredMachineViewModel(Dispatcher? dispatcher, ILocalizationService localization) : base(dispatcher)
    {
        _localization = localization;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IEmulatorProfileSelector.SelectedProfileId) && !_applying)
                SyncConfigurationProfile();
        };
    }

    protected abstract string ConfigurationMachineId { get; }
    protected abstract IReadOnlyList<FixedMachineProfile> ConfigurationProfiles { get; }

    public ConfigurationCatalog Catalog => _catalog ??= new(ConfigurationMachineId,
        [.. ConfigurationProfiles.Select(p => new BoardSpec(p.Id, p.DisplayName, [],
            p.RamKb is { } ram ? [ram] : [], p.RamKb ?? 0,
            p.ClockHz is { } clock ? [clock] : [], p.ClockHz ?? 0,
            p.RomFiles is { Count: > 0 } ? [new("romSet", "Configurator_SystemRom", ParameterKind.RomSet, [], "system")] : null,
            p.RomFiles is { Count: > 0 } files ? [new("system", "Configurator_SystemRom", null, files)] : null))], [], [],
        [.. ConfigurationProfiles.Select(p => new MachineConfiguration(p.Id, p.DisplayName, p.Id, [],
            BuiltIn: true,
            Parameters: p.RomFiles is { Count: > 0 } ? new Dictionary<string, string> { ["romSet"] = "system" } : null)
            .WithNumberParameter(MachineConfiguration.RamParameter, p.RamKb)
            .WithNumberParameter(MachineConfiguration.ClockParameter, p.ClockHz))]);

    public IRomSetCatalog RomSets => new ProfileRomSetCatalog(Catalog, MissingRoms);

    private IReadOnlyList<string> MissingRoms(string profileId) =>
    [
        .. ConfigurationProfiles.First(p => p.Id == profileId).RomFiles?.Where(file =>
            !file.Paths.Any(path => LocalRomFiles.ExistsInParents(path, 8))).Select(file => System.IO.Path.GetFileName(file.Paths[0])) ?? []
    ];

    private IEmulatorProfileSelector Selector => (IEmulatorProfileSelector)this;
    private MachineConfiguration Current => Catalog.Presets.Single(p => p.Id == Selector.SelectedProfileId);
    public MachineConfiguration Configuration => _configuration ?? Current;
    public MachineConfiguration? ActiveConfiguration => IsPoweredOn ? _active ?? Current : null;
    public string? ConfigurationRefusal { get; private set; }

    public bool SetConfiguration(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (Catalog.Board(configuration.BoardKey) is null) return false;
        _active = ActiveConfiguration;
        _configuration = configuration;
        OnPropertyChanged(nameof(Configuration));
        return true;
    }

    public override bool PowerOn() => PrepareConfiguration() && base.PowerOn();

    protected bool PrepareConfiguration()
    {
        var configuration = Configuration;
        var preset = Catalog.Presets.FirstOrDefault(p => p.BoardKey == configuration.BoardKey);
        bool valid = preset is not null
            && configuration.Components.Count == 0
            && (configuration.Parameters?.All(p => p.Key is MachineConfiguration.RamParameter or MachineConfiguration.ClockParameter or "romSet"
                && p.Value == preset.Parameter(p.Key, "")) ?? true)
            && new ConfigurationValidator(Catalog).Validate(configuration).IsValid;
        _applying = true;
        try
        {
            if (!valid || !Selector.SelectProfile(configuration.BoardKey))
            {
                ConfigurationRefusal = _localization.Format("Configurator_Invalid", 1);
                OnPropertyChanged(nameof(ConfigurationRefusal));
                return false;
            }
        }
        finally { _applying = false; }
        _configuration = _active = configuration;
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
        return true;
    }

    protected void SyncConfigurationProfile()
    {
        if (_catalog is null || _applying) return;
        _configuration = _active = Current;
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(Configuration));
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
    }
}
