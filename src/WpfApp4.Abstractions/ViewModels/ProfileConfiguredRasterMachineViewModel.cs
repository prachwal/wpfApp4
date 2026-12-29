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
    private readonly ConfigurationStore? _configurationStore;

    protected ProfileConfiguredRasterMachineViewModel(IRasterMachineSession session, IUserSettingsService settings,
        ILocalizationService localization, string machineId, string titleKey, string debuggerMemoryAddressHex,
        IWindowFullscreenService? fullscreenService = null, ConfigurationStore? configurationStore = null)
        : base(session, settings, localization, machineId, titleKey, debuggerMemoryAddressHex, fullscreenService)
    {
        _session = session;
        _configurationStore = configurationStore;
        Catalog = BuildCatalog();
        RomSets = new ProfileRomSetCatalog(Catalog, MissingRoms);
        if (_configurationStore is not null)
        {
            _configurationStore.Changed += OnConfigurationStoreChanged;
            RefreshMergedProfiles();
        }
    }

    public ConfigurationCatalog Catalog { get; }
    public IRomSetCatalog RomSets { get; }
    public IReadOnlyList<ResolvedProfile> ResolvedProfiles { get; private set; } = [];
    private MachineConfiguration Current =>
        ResolvedProfiles.FirstOrDefault(profile => profile.Configuration.Id == SelectedProfileId)?.Configuration
        ?? Catalog.Presets.FirstOrDefault(profile => profile.Id == SelectedProfileId)
        ?? Catalog.Presets[0];
    public MachineConfiguration Configuration => _configuration ?? Current;
    public MachineConfiguration? ActiveConfiguration => IsPoweredOn ? _active ?? Current : null;
    public string? ConfigurationRefusal { get; private set; }

    protected virtual ConfigurationCatalog BuildCatalog()
    {
        List<BoardSpec> boards = [];
        List<MachineConfiguration> presets = [];
        foreach (var profile in _session.Profiles)
        {
            var files = _session.SystemRomFiles(profile.Id);
            boards.Add(files.Count == 0 ? new(profile.Id, profile.DisplayName, [], [], 0, [], 0)
                : new(profile.Id, profile.DisplayName, [], [], 0, [], 0,
                    [new("romSet", "Configurator_SystemRom", ParameterKind.RomSet, [], "system")],
                    [new("system", "Configurator_SystemRom", null, files)]));
            presets.Add(new(profile.Id, profile.DisplayName, profile.Id, [], BuiltIn: true,
                Parameters: files.Count == 0 ? null : new Dictionary<string, string> { ["romSet"] = "system" }));
        }
        return new(MachineId, boards, [], [], presets);
    }

    protected virtual bool ApplyMachineConfiguration(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.Components.Count == 0
            && new ConfigurationValidator(Catalog).Validate(configuration).IsValid
            && SelectProfile(configuration.BoardKey);
    }

    public virtual bool SetConfiguration(MachineConfiguration configuration)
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
        if (!ApplyMachineConfiguration(configuration))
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

    private void OnConfigurationStoreChanged() => RefreshMergedProfiles();

    private void RefreshMergedProfiles()
    {
        if (_configurationStore is null)
        {
            return;
        }

        IReadOnlyList<ResolvedProfile> resolved = _configurationStore.ResolveForCatalog(Catalog);
        ResolvedProfiles = resolved;
        OnPropertyChanged(nameof(ResolvedProfiles));

        List<EmulatorProfileInfo>? merged = null;
        foreach (ResolvedProfile entry in resolved)
        {
            if (entry.Origin != ProfileOrigin.Custom)
            {
                continue;
            }

            merged ??= [.. _session.Profiles];
            merged.Add(new EmulatorProfileInfo(entry.Configuration.Id, entry.Configuration.Name));
        }

        UpdateAvailableProfiles(merged ?? _session.Profiles);
    }

    protected override void OnDisposing()
    {
        if (_configurationStore is not null)
        {
            _configurationStore.Changed -= OnConfigurationStoreChanged;
        }

        base.OnDisposing();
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
