using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Modules.Configurator.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Configurator.ViewModels;

/// <summary>
/// The configuration designer: edits the configuration of one machine copy (board, cards in slots, jumpers, connectors, board parameters)
/// and keeps the library of profiles. Every change goes through <see cref="ConfigurationWorkflow"/> and <see cref="ConfigurationEdits"/>, the
/// same code MCP <c>machine_configure</c> runs, and is stored in the machine at once (as MCP does); the machine takes it at <see cref="ApplyCommand"/>
/// (a reset), and <see cref="RevertCommand"/> returns to what it was built from. The page knows only the shared contracts, never PC types.
/// </summary>
public sealed partial class ConfiguratorViewModel : ViewModelBase, IDisposable
{
    private readonly ILocalizationService _localization;
    private readonly IConfigurableMachines _machines;
    private readonly IConfigurationFileDialogs _dialogs;
    private readonly ConfigurationStore? _store;
    private readonly ILogger<ConfiguratorViewModel> _logger;
    private IEmulatorRuntimeController? _machine;
    private IEmulatorConfigurationController? _controller;
    private string? _openKey;
    private string? _pendingMachineKey;
    private bool _building;
    private bool _disposed;

    public ConfiguratorViewModel(
        ILocalizationService localization,
        IConfigurableMachines machines,
        IConfigurationFileDialogs dialogs,
        ConfigurationStore? store = null,
        ILogger<ConfiguratorViewModel>? logger = null,
        IProfileVerificationService? verification = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(machines);
        ArgumentNullException.ThrowIfNull(dialogs);
        _localization = localization;
        _machines = machines;
        _dialogs = dialogs;
        _store = store;
        _logger = logger ?? NullLogger<ConfiguratorViewModel>.Instance;

        Editor = new MachineConfigurationEditorViewModel(localization, verification);
        Editor.PropertyChanged += OnEditorPropertyChanged;
        Editor.ConfigurationApplied += LogApplied;
        Editor.ConfigurationApplyRefused += LogRefused;

        _machines.Changed += OnMachinesChanged;
        _localization.LanguageChanged += OnLanguageChanged;
        if (_store is not null)
        {
            _store.Changed += OnStoreChanged;
        }

        RefreshMachines();
    }

    public MachineConfigurationEditorViewModel Editor { get; }

    public override string Title => _localization.GetString("Configurator_Title");

    public ILocalizationService Loc => _localization;

    public bool HasLibrary => _store is not null;

    [ObservableProperty]
    public partial IReadOnlyList<ConfigurableMachine> MachineChoices { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMachine))]
    [NotifyPropertyChangedFor(nameof(HasNoMachine))]
    public partial ConfigurableMachine? SelectedMachine { get; set; }

    public bool HasMachine => SelectedMachine is not null && _controller is not null;

    public bool HasNoMachine => !HasMachine;

    public string ConfigurationName => Editor.ConfigurationName;

    public string BoardName => Editor.BoardName;

    public bool HasSlots => Editor.HasSlots;

    public IReadOnlyList<ConfigParameterViewModel> Parameters => Editor.Parameters;

    public IReadOnlyList<ParameterGroupViewModel> ParameterGroups => Editor.ParameterGroups;

    public IReadOnlyList<BoardSpec> AvailableBoards => Editor.AvailableBoards;

    public bool HasMultipleBoards => Editor.AvailableBoards.Count > 1;

    public BoardSpec? SelectedBoard
    {
        get => Editor.SelectedBoard;
        set => Editor.SelectedBoard = value;
    }

    public IReadOnlyList<ConfigSlotRowViewModel> Rows => Editor.Rows;

    public ConfigSlotRowViewModel? SelectedRow
    {
        get => Editor.SelectedRow;
        set => Editor.SelectedRow = value;
    }

    public IReadOnlyList<ConfigPaletteItem> Palette => Editor.Palette;

    public ConfigPaletteItem? SelectedPaletteItem
    {
        get => Editor.SelectedPaletteItem;
        set => Editor.SelectedPaletteItem = value;
    }

    public IReadOnlyList<ConfigIssueItem> Issues => Editor.Issues;

    public string ValidityText => Editor.ValidityText;

    public string FreeSlotsText => Editor.FreeSlotsText;

    public string StatusText => Editor.StatusText;

    public bool ResetPending => Editor.ResetPending;

    /// <summary>Why the machine refused the last start or reset from this configuration (its own text), or empty.</summary>
    public string RefusalText => Editor.RefusalText;

    public string Message => Editor.Message;

    public bool MessageIsError => Editor.MessageIsError;

    [ObservableProperty]
    public partial IReadOnlyList<ConfigProfileItem> Profiles { get; set; } = [];

    [ObservableProperty]
    public partial ConfigProfileItem? SelectedProfile { get; set; }

    [ObservableProperty]
    public partial string ProfileName { get; set; } = string.Empty;

    public IRelayCommand AddCardCommand => Editor.AddCardCommand;

    public IRelayCommand RemoveSelectedCardCommand => Editor.RemoveSelectedCardCommand;

    public IRelayCommand ApplyCommand => Editor.ApplyCommand;

    public IRelayCommand RevertCommand => Editor.RevertCommand;

    /// <summary>The selected machine's configuration, as a copy for tests and bindings; null without a machine.</summary>
    public MachineConfiguration? CurrentConfiguration => Editor.CurrentConfiguration;

    public override void OnNavigatedTo() => OnNavigatedTo(null);

    public override void OnNavigatedTo(object? parameter)
    {
        if (parameter is string machineKey && !string.IsNullOrWhiteSpace(machineKey))
        {
            _pendingMachineKey = machineKey;
        }

        RefreshMachines();
        Editor.Rebuild();
        RebuildLibrary();
    }

    partial void OnSelectedMachineChanged(ConfigurableMachine? value)
    {
        if (value is not null && value.Key == _openKey && _controller is not null)
        {
            return;
        }

        _openKey = value?.Key;
        _machine = null;
        _controller = null;
        if (value is not null)
        {
            try
            {
                (_machine, _controller) = value.Open();
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidCastException or ArgumentException)
            {
                LogOpenFailed(value.Key, exception);
                Editor.SetError(exception.Message);
            }
        }

        OnPropertyChanged(nameof(HasMachine));
        OnPropertyChanged(nameof(HasNoMachine));
        Editor.Attach(_machine, _controller);
        RebuildLibrary();
        NotifyLibraryCommands();
    }

    partial void OnSelectedProfileChanged(ConfigProfileItem? value)
    {
        if (value is not null && !_building)
        {
            ProfileName = value.Name;
        }

        NotifyLibraryCommands();
    }

    private void NotifyLibraryCommands()
    {
        LoadProfileCommand.NotifyCanExecuteChanged();
        CloneProfileCommand.NotifyCanExecuteChanged();
        ResetProfileCommand.NotifyCanExecuteChanged();
        DeleteProfileCommand.NotifyCanExecuteChanged();
    }

    private bool CanLoadProfile() => HasMachine && SelectedProfile is not null;

    private bool CanCloneProfile() => HasMachine && _store is not null;

    private bool CanResetProfile() => HasMachine && SelectedProfile is { Origin: ProfileOrigin.ModifiedBuiltIn };

    private bool CanDeleteProfile() => SelectedProfile is { Origin: ProfileOrigin.Custom };

    [RelayCommand]
    private void Refresh()
    {
        RefreshMachines();
        Editor.Rebuild();
        RebuildLibrary();
    }

    [RelayCommand(CanExecute = nameof(CanLoadProfile))]
    private void LoadProfile()
    {
        if (_controller is not { } controller || SelectedProfile is not { } profile)
        {
            return;
        }

        Try(() => Editor.RunStoring(() => ConfigurationWorkflow.Store(controller, ConfigurationWorkflow.LoadPreset(controller.Catalog, _store, profile.Id))));
    }

    [RelayCommand]
    private void SaveProfile()
    {
        if (_controller is not { } controller)
        {
            return;
        }

        string? name = string.IsNullOrWhiteSpace(ProfileName) ? null : ProfileName.Trim();
        Try(() =>
        {
            bool asNew = name is not null && !string.Equals(name, controller.Configuration.Name, StringComparison.Ordinal);
            MachineConfiguration saved = ConfigurationWorkflow.SaveToLibrary(controller, _store, name, asNew: asNew);
            Editor.RunStoring(() => ConfigurationWorkflow.Store(controller, saved));
            RebuildLibrary(saved.Id);
            ProfileName = saved.Name;
            Editor.SetInfo(_localization.Format("Configurator_Saved", saved.Name));
        });
    }

    [RelayCommand(CanExecute = nameof(CanCloneProfile))]
    private void CloneProfile()
    {
        if (_controller is not { } controller)
        {
            return;
        }

        string trimmed = ProfileName.Trim();
        string cloneName = !string.IsNullOrEmpty(trimmed) && !string.Equals(trimmed, controller.Configuration.Name, StringComparison.Ordinal)
            ? trimmed
            : $"{controller.Configuration.Name} (Custom)";
        Try(() =>
        {
            MachineConfiguration cloned = ConfigurationWorkflow.CloneInLibrary(controller, _store, cloneName);
            Editor.RunStoring(() => ConfigurationWorkflow.Store(controller, cloned));
            RebuildLibrary(cloned.Id);
            ProfileName = cloned.Name;
            Editor.SetInfo(_localization.Format("Configurator_Cloned", cloned.Name));
        });
    }

    [RelayCommand(CanExecute = nameof(CanResetProfile))]
    private void ResetProfile()
    {
        if (_controller is not { } controller || SelectedProfile is not { Origin: ProfileOrigin.ModifiedBuiltIn } profile)
        {
            return;
        }

        Try(() =>
        {
            MachineConfiguration reset = ConfigurationWorkflow.ResetToBuiltIn(controller.Catalog, _store, profile.Id);
            Editor.RunStoring(() => ConfigurationWorkflow.Store(controller, reset));
            RebuildLibrary(reset.Id);
            ProfileName = reset.Name;
            Editor.SetInfo(_localization.Format("Configurator_ResetDone", reset.Name));
        });
    }

    [RelayCommand(CanExecute = nameof(CanDeleteProfile))]
    private void DeleteProfile()
    {
        if (SelectedProfile is not { Origin: ProfileOrigin.Custom } profile)
        {
            return;
        }

        Try(() =>
        {
            ConfigurationWorkflow.DeleteFromLibrary(_store, profile.Id);
            RebuildLibrary();
            Editor.SetInfo(_localization.Format("Configurator_Deleted", profile.Name));
        });
    }

    [RelayCommand]
    private void Import()
    {
        if (_controller is not { } controller || _dialogs.ChooseImport() is not { } path)
        {
            return;
        }

        Try(() =>
        {
            Editor.RunStoring(() => ConfigurationWorkflow.Store(controller, ConfigurationWorkflow.LoadFile(path)));
            Editor.SetInfo(_localization.Format("Configurator_Imported", controller.Configuration.Name));
        });
    }

    [RelayCommand]
    private void Export()
    {
        if (_controller is not { } controller || _dialogs.ChooseExport(controller.Configuration.Id + ".json") is not { } path)
        {
            return;
        }

        Try(() =>
        {
            ConfigurationWorkflow.Export(controller.Configuration, path);
            Editor.SetInfo(_localization.Format("Configurator_Exported", path));
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Editor.PropertyChanged -= OnEditorPropertyChanged;
        Editor.ConfigurationApplied -= LogApplied;
        Editor.ConfigurationApplyRefused -= LogRefused;
        Editor.Dispose();
        _machines.Changed -= OnMachinesChanged;
        _localization.LanguageChanged -= OnLanguageChanged;
        if (_store is not null)
        {
            _store.Changed -= OnStoreChanged;
        }
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            Editor.Rebuild();
            Editor.SetError(exception.Message);
        }
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is
            nameof(MachineConfigurationEditorViewModel.BoardParameters) or
            nameof(MachineConfigurationEditorViewModel.SelectedSlot))
        {
            return;
        }

        if (!string.IsNullOrEmpty(e.PropertyName))
        {
            OnPropertyChanged(e.PropertyName);
            if (e.PropertyName == nameof(MachineConfigurationEditorViewModel.AvailableBoards))
            {
                OnPropertyChanged(nameof(HasMultipleBoards));
            }
        }
    }

    private void OnMachinesChanged() => RefreshMachines();

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        OnPropertyChanged(nameof(Title));
        RebuildLibrary();
    }

    private void OnStoreChanged() => RebuildLibrary();

    /// <summary>Re-reads the list of machine copies; keeps the selection when its copy is still there or honours a pending preselection.</summary>
    private void RefreshMachines()
    {
        IReadOnlyList<ConfigurableMachine> list = _machines.List();
        MachineChoices = list;

        if (_pendingMachineKey is { } pendingKey)
        {
            ConfigurableMachine? target = list.FirstOrDefault(item => string.Equals(item.Key, pendingKey, StringComparison.OrdinalIgnoreCase));
            _pendingMachineKey = null;
            if (target is not null)
            {
                SelectedMachine = target;
                return;
            }
        }

        if (SelectedMachine is { } current)
        {
            ConfigurableMachine? same = list.FirstOrDefault(item => item.Key == current.Key);
            if (same is null)
            {
                SelectedMachine = null;
            }
            else if (!ReferenceEquals(same, current))
            {
                // The same copy under a new descriptor: the machine we already watch stays.
                SelectedMachine = same;
            }
        }

        if (SelectedMachine is null && list.Count > 0)
        {
            SelectedMachine = list[0];
        }
    }

    private void RebuildLibrary(string? selectId = null)
    {
        _building = true;
        try
        {
            if (_store is null || _controller is not { } controller)
            {
                Profiles = [];
                SelectedProfile = null;
                return;
            }

            string? keep = selectId ?? SelectedProfile?.Id;
            Profiles =
            [
                .. _store.ResolveForCatalog(controller.Catalog)
                    .Select(item => new ConfigProfileItem(
                        item.Configuration.Id,
                        item.Configuration.Name,
                        controller.Catalog.Board(item.Configuration.BoardKey)!.DisplayName,
                        item.Origin,
                        OriginBadge(item.Origin))),
            ];
            SelectedProfile = Profiles.FirstOrDefault(item => string.Equals(item.Id, keep, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _building = false;
            NotifyLibraryCommands();
        }
    }

    private string OriginBadge(ProfileOrigin origin) => origin switch
    {
        ProfileOrigin.ModifiedBuiltIn => _localization.GetString("Configurator_Origin_Modified"),
        ProfileOrigin.Custom => _localization.GetString("Configurator_Origin_Custom"),
        _ => _localization.GetString("Configurator_Origin_BuiltIn"),
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Configurator applied configuration '{ConfigurationId}'.")]
    private partial void LogApplied(string configurationId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Configurator: configuration '{ConfigurationId}' refused: {Reason}")]
    private partial void LogRefused(string configurationId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Configurator could not open machine '{Machine}'.")]
    private partial void LogOpenFailed(string machine, Exception exception);
}
