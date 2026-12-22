using System.IO;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>Exposes a machine's existing fixed profiles to the configurator.</summary>
public abstract class ProfileConfiguredRasterMachineViewModel : RasterMachineViewModel, IEmulatorConfigurationController
{
    private MachineConfiguration? _configuration;
    private MachineConfiguration? _active;
    private readonly IRasterMachineSession _session;

    protected ProfileConfiguredRasterMachineViewModel(IRasterMachineSession session, IUserSettingsService settings,
        ILocalizationService localization, string machineId, string titleKey, string debuggerMemoryAddressHex,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, machineId, titleKey, debuggerMemoryAddressHex, fullscreenService)
    {
        _session = session;
        List<BoardSpec> boards = [];
        List<MachineConfiguration> presets = [];
        foreach (var profile in session.Profiles)
        {
            var files = session.SystemRomFiles(profile.Id);
            boards.Add(files.Count == 0 ? new(profile.Id, profile.DisplayName, [], [], 0, [], 0)
                : new(profile.Id, profile.DisplayName, [], [], 0, [], 0,
                    [new("romSet", "Configurator_SystemRom", ParameterKind.RomSet, [], "system")],
                    [new("system", "Configurator_SystemRom", null, files)]));
            presets.Add(new(profile.Id, profile.DisplayName, profile.Id, [], BuiltIn: true,
                Parameters: files.Count == 0 ? null : new Dictionary<string, string> { ["romSet"] = "system" }));
        }
        Catalog = new(machineId, boards, [], [], presets);
        RomSets = new ProfileRomSetCatalog(Catalog, MissingRoms);
    }

    public ConfigurationCatalog Catalog { get; }
    public IRomSetCatalog RomSets { get; }
    private MachineConfiguration Current => Catalog.Presets.Single(profile => profile.Id == SelectedProfileId);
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

    protected override bool PrepareConfiguration()
    {
        var configuration = Configuration;
        if (configuration.RamKb is not null || configuration.ClockHz is not null
            || configuration.Components.Count != 0
            || configuration.HardDiskImage is not null || configuration.FloppyAImage is not null
            || !new ConfigurationValidator(Catalog).Validate(configuration).IsValid
            || !SelectProfile(configuration.BoardKey))
        {
            ConfigurationRefusal = Loc.Format("Configurator_Invalid", 1);
            OnPropertyChanged(nameof(ConfigurationRefusal));
            return false;
        }
        _configuration = _active = configuration;
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
        return true;
    }

    private IReadOnlyList<string> MissingRoms(string profileId) =>
    [
        .. _session.SystemRomFiles(profileId)
            .Where(file => !file.Paths.Any(_session.SystemRomExists))
            .Select(file => Path.GetFileName(file.Paths[0])),
    ];

    protected override void OnProfileSelected()
    {
        _configuration = _active = Current;
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(Configuration));
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
    }

    protected override void AfterStateRestored()
    {
        OnProfileSelected();
        base.AfterStateRestored();
    }
}
