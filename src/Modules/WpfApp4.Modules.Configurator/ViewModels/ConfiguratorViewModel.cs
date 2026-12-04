using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration;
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
    private INotifyPropertyChanged? _watched;
    private string? _openKey;
    private bool _editing;
    private bool _disposed;

    public ConfiguratorViewModel(ILocalizationService localization, IConfigurableMachines machines, IConfigurationFileDialogs dialogs,
        ConfigurationStore? store = null, ILogger<ConfiguratorViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(machines);
        ArgumentNullException.ThrowIfNull(dialogs);
        _localization = localization;
        _machines = machines;
        _dialogs = dialogs;
        _store = store;
        _logger = logger ?? NullLogger<ConfiguratorViewModel>.Instance;
        _machines.Changed += OnMachinesChanged;
        _localization.LanguageChanged += OnLanguageChanged;
        if (_store is not null)
        {
            _store.Changed += OnStoreChanged;
        }

        RefreshMachines();
    }

    public override string Title => _localization.GetString("Configurator_Title");

    public ILocalizationService Loc => _localization;

    public bool HasLibrary => _store is not null;

    [ObservableProperty]
    private IReadOnlyList<ConfigurableMachine> _machineChoices = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMachine)), NotifyPropertyChangedFor(nameof(HasNoMachine))]
    private ConfigurableMachine? _selectedMachine;

    public bool HasMachine => SelectedMachine is not null && _controller is not null;

    public bool HasNoMachine => !HasMachine;

    [ObservableProperty]
    private string _configurationName = string.Empty;

    [ObservableProperty]
    private string _boardName = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<int> _ramOptions = [];

    [ObservableProperty]
    private int _selectedRamKb;

    [ObservableProperty]
    private IReadOnlyList<long> _clockOptions = [];

    [ObservableProperty]
    private long _selectedClockHz;

    [ObservableProperty]
    private IReadOnlyList<ConfigParameterViewModel> _parameters = [];

    [ObservableProperty]
    private IReadOnlyList<ConfigSlotRowViewModel> _rows = [];

    [ObservableProperty]
    private ConfigSlotRowViewModel? _selectedRow;

    [ObservableProperty]
    private IReadOnlyList<ConfigPaletteItem> _palette = [];

    [ObservableProperty]
    private ConfigPaletteItem? _selectedPaletteItem;

    [ObservableProperty]
    private IReadOnlyList<ConfigIssueItem> _issues = [];

    [ObservableProperty]
    private string _validityText = string.Empty;

    [ObservableProperty]
    private string _freeSlotsText = string.Empty;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private bool _resetPending;

    /// <summary>Why the machine refused the last start or reset from this configuration (its own text), or empty.</summary>
    [ObservableProperty]
    private string _refusalText = string.Empty;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private bool _messageIsError;

    [ObservableProperty]
    private IReadOnlyList<ConfigProfileItem> _profiles = [];

    [ObservableProperty]
    private ConfigProfileItem? _selectedProfile;

    [ObservableProperty]
    private string _profileName = string.Empty;

    public override void OnNavigatedTo()
    {
        RefreshMachines();
        Rebuild();
    }

    partial void OnSelectedMachineChanged(ConfigurableMachine? value)
    {
        if (value is not null && value.Key == _openKey && _controller is not null)
        {
            return;
        }

        Unwatch();
        _openKey = value?.Key;
        _machine = null;
        _controller = null;
        if (value is not null)
        {
            try
            {
                (_machine, _controller) = value.Open();
                _watched = _controller as INotifyPropertyChanged;
                if (_watched is not null)
                {
                    _watched.PropertyChanged += OnControllerChanged;
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidCastException or ArgumentException)
            {
                LogOpenFailed(value.Key, exception);
                Fail(exception.Message);
            }
        }

        OnPropertyChanged(nameof(HasMachine));
        OnPropertyChanged(nameof(HasNoMachine));
        SelectedRow = null;
        Rebuild();
    }

    partial void OnSelectedRamKbChanged(int value)
    {
        if (!_building && value != 0 && _controller is { } controller)
        {
            Edit("board", () => ConfigurationEdits.SetBoard(controller.Catalog, controller.Configuration, value, null));
        }
    }

    partial void OnSelectedClockHzChanged(long value)
    {
        if (!_building && value != 0 && _controller is { } controller)
        {
            Edit("board", () => ConfigurationEdits.SetBoard(controller.Catalog, controller.Configuration, null, value));
        }
    }

    partial void OnSelectedProfileChanged(ConfigProfileItem? value)
    {
        if (value is not null && !_building && string.IsNullOrWhiteSpace(ProfileName))
        {
            ProfileName = value.BuiltIn ? string.Empty : value.Name;
        }

        LoadProfileCommand.NotifyCanExecuteChanged();
        DeleteProfileCommand.NotifyCanExecuteChanged();
    }

    private bool _building;

    private bool CanLoadProfile() => HasMachine && SelectedProfile is not null;

    private bool CanDeleteProfile() => SelectedProfile is { BuiltIn: false };

    /// <summary>The selected machine's configuration, as a copy for tests and bindings; null without a machine.</summary>
    public MachineConfiguration? CurrentConfiguration => _controller?.Configuration;

    [RelayCommand]
    private void AddCard()
    {
        if (_controller is not { } controller || SelectedPaletteItem is not { } item)
        {
            return;
        }

        // A free slot picked in the list takes the card; otherwise the first free slot that fits.
        string? slot = SelectedRow is { IsEmpty: true, SlotId: { } picked } ? picked : null;
        Edit("place", () => ConfigurationEdits.Place(controller.Catalog, controller.Configuration, item.CardId, slot));
    }

    [RelayCommand]
    private void RemoveSelectedCard()
    {
        if (SelectedRow is { CanRemove: true } row)
        {
            RemoveRow(row);
        }
    }

    [RelayCommand]
    private void Apply()
    {
        if (_machine is not { } machine || _controller is not { } controller)
        {
            return;
        }

        try
        {
            string? note = ConfigurationWorkflow.Apply(machine, controller, _localization.GetString);
            Rebuild();
            if (note is null)
            {
                Info(_localization.GetString("Configurator_Applied"));
            }
            else
            {
                Info(_localization.GetString("Configurator_AppliedPoweredOff"));
            }

            LogApplied(controller.Configuration.Id);
        }
        catch (InvalidOperationException exception)
        {
            // The text is the validator's errors or the machine's own refusal.
            Rebuild();
            Fail(exception.Message);
            LogRefused(controller.Configuration.Id, exception.Message);
        }
    }

    [RelayCommand]
    private void Revert()
    {
        if (_controller is not { } controller)
        {
            return;
        }

        try
        {
            RunStoring(() => ConfigurationWorkflow.Revert(controller));
            Info(_localization.GetString("Configurator_Reverted"));
        }
        catch (InvalidOperationException exception)
        {
            Fail(exception.Message);
        }
    }

    [RelayCommand]
    private void Refresh()
    {
        RefreshMachines();
        Rebuild();
    }

    [RelayCommand(CanExecute = nameof(CanLoadProfile))]
    private void LoadProfile()
    {
        if (_controller is not { } controller || SelectedProfile is not { } profile)
        {
            return;
        }

        Try(() => RunStoring(() => ConfigurationWorkflow.Store(controller, ConfigurationWorkflow.LoadPreset(controller.Catalog, _store, profile.Id))));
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
            MachineConfiguration saved = ConfigurationWorkflow.SaveToLibrary(controller, _store, name, asNew: name is not null && name != controller.Configuration.Name);
            RunStoring(() => ConfigurationWorkflow.Store(controller, saved));
            Info(_localization.Format("Configurator_Saved", saved.Name));
        });
    }

    [RelayCommand(CanExecute = nameof(CanDeleteProfile))]
    private void DeleteProfile()
    {
        if (SelectedProfile is not { BuiltIn: false } profile)
        {
            return;
        }

        Try(() =>
        {
            ConfigurationWorkflow.DeleteFromLibrary(_store, profile.Id);
            Info(_localization.Format("Configurator_Deleted", profile.Name));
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
            RunStoring(() => ConfigurationWorkflow.Store(controller, ConfigurationWorkflow.LoadFile(path)));
            Info(_localization.Format("Configurator_Imported", controller.Configuration.Name));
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
            Info(_localization.Format("Configurator_Exported", path));
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Unwatch();
        _machines.Changed -= OnMachinesChanged;
        _localization.LanguageChanged -= OnLanguageChanged;
        if (_store is not null)
        {
            _store.Changed -= OnStoreChanged;
        }
    }

    private void RemoveRow(ConfigSlotRowViewModel row)
    {
        if (_controller is { } controller && row.CardId is { } cardId)
        {
            Edit("remove", () => ConfigurationEdits.Remove(controller.Catalog, controller.Configuration, cardId, row.SlotId));
        }
    }

    private void OnJumperChanged(ConfigJumperViewModel jumper)
    {
        if (_building || _controller is not { } controller || SelectedRow is not { CardId: { } cardId } row || jumper.Selected is not { } option)
        {
            return;
        }

        Edit("jumper", () => ConfigurationEdits.SetJumper(controller.Catalog, controller.Configuration, cardId, row.SlotId, jumper.Key, option.Value));
    }

    private void OnParameterChanged(ConfigParameterViewModel parameter)
    {
        if (_building || _controller is not { } controller || parameter.Selected is not { } option)
        {
            return;
        }

        Edit("parameter", () => ConfigurationEdits.SetParameter(controller.Catalog, controller.Configuration, parameter.Key, option.Value));
    }

    private void OnConnectorChanged(ConfigConnectorViewModel connector)
    {
        if (_building || _controller is not { } controller || SelectedRow is not { CardId: { } cardId } row || connector.Selected is not { } device)
        {
            return;
        }

        Edit(device.Value.Length == 0 ? "detach" : "attach", () => device.Value.Length == 0
            ? ConfigurationEdits.Detach(controller.Configuration, cardId, row.SlotId, connector.Id)
            : ConfigurationEdits.Attach(controller.Catalog, controller.Configuration, cardId, row.SlotId, connector.Id, device.Value));
    }

    /// <summary>Runs an edit of the configuration and shows the result; a refused edit is shown as a message and nothing changes.</summary>
    private void Edit(string action, Func<EditResult> edit)
    {
        if (_controller is not { } controller)
        {
            return;
        }

        try
        {
            RunStoring(() => ConfigurationWorkflow.Edit(controller, edit(), action));
            Message = string.Empty;
        }
        catch (ArgumentException exception)
        {
            Rebuild();
            Fail(_localization.Format("Configurator_EditRefused", exception.Message));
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
            Rebuild();
            Fail(exception.Message);
        }
    }

    /// <summary>The machine raises a change for its own store; the page rebuilds once, afterwards.</summary>
    private void RunStoring(Action store)
    {
        _editing = true;
        try
        {
            store();
        }
        finally
        {
            _editing = false;
        }

        Rebuild();
    }

    private void Info(string text)
    {
        Message = text;
        MessageIsError = false;
    }

    private void Fail(string text)
    {
        Message = text;
        MessageIsError = true;
    }

    private void OnControllerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_editing && e.PropertyName is nameof(IEmulatorConfigurationController.Configuration) or nameof(IEmulatorConfigurationController.ActiveConfiguration) or null or "")
        {
            Rebuild();
        }
    }

    private void OnMachinesChanged() => RefreshMachines();

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        OnPropertyChanged(nameof(Title));
        Rebuild();
    }

    private void OnStoreChanged()
    {
        _building = true;
        try
        {
            RebuildLibrary();
        }
        finally
        {
            _building = false;
        }
    }

    private void Unwatch()
    {
        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnControllerChanged;
            _watched = null;
        }
    }

    /// <summary>Re-reads the list of machine copies; keeps the selection when its copy is still there.</summary>
    private void RefreshMachines()
    {
        IReadOnlyList<ConfigurableMachine> list = _machines.List();
        MachineChoices = list;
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

    /// <summary>Reads the machine's configuration again and rebuilds everything the page shows from it.</summary>
    private void Rebuild()
    {
        _building = true;
        try
        {
            RebuildCore();
            RebuildLibrary();
        }
        finally
        {
            _building = false;
        }
    }

    private void RebuildCore()
    {
        string Text(string key) => _localization.GetString(key);
        if (_controller is not { } controller)
        {
            Rows = [];
            Palette = [];
            Issues = [];
            Parameters = [];
            ConfigurationName = string.Empty;
            BoardName = string.Empty;
            ValidityText = string.Empty;
            FreeSlotsText = string.Empty;
            StatusText = string.Empty;
            RefusalText = string.Empty;
            ResetPending = false;
            return;
        }

        ConfigurationCatalog catalog = controller.Catalog;
        MachineConfiguration configuration = controller.Configuration;
        BoardSpec? board = catalog.Board(configuration.BoardKey);
        ConfigurationName = configuration.Name;
        BoardName = board?.DisplayName ?? configuration.BoardKey;

        RamOptions = board?.RamKb ?? [];
        SelectedRamKb = configuration.RamKb ?? board?.DefaultRamKb ?? 0;
        ClockOptions = board?.ClocksHz ?? [];
        SelectedClockHz = configuration.ClockHz ?? board?.DefaultClockHz ?? 0;
        Parameters =
        [
            .. (board?.ParameterList ?? []).Select(parameter =>
            {
                List<ConfigChoice> options = [.. parameter.Options.Select(option => new ConfigChoice(option.Value, Text(option.Label)))];
                string chosen = configuration.Parameter(parameter.Key, parameter.Default) ?? parameter.Default;
                return new ConfigParameterViewModel(parameter.Key, Text(parameter.Label), options, options.FirstOrDefault(item => item.Value == chosen), OnParameterChanged);
            }),
        ];

        // Rows: every slot (with its card or empty), then the parts that have no slot (built into the board, coprocessor...).
        string? keepSlot = SelectedRow?.SlotId;
        string? keepCard = SelectedRow?.CardId;
        List<ConfigSlotRowViewModel> rows = [];
        HashSet<PlacedComponent> shown = [];
        foreach (SlotSpec slot in board?.Slots ?? [])
        {
            PlacedComponent? placed = configuration.Components.FirstOrDefault(item => item.SlotId == slot.Id);
            if (placed is not null)
            {
                _ = shown.Add(placed);
            }

            rows.Add(Row(catalog, board!, slot, placed, Text));
        }

        foreach (PlacedComponent placed in configuration.Components.Where(item => !shown.Contains(item)))
        {
            rows.Add(Row(catalog, board, null, placed, Text));
        }

        Rows = rows;
        SelectedRow = rows.FirstOrDefault(item => item.SlotId == keepSlot && item.CardId == keepCard && (keepSlot is not null || keepCard is not null))
            ?? rows.FirstOrDefault(item => item.SlotId is not null && item.SlotId == keepSlot);

        // Card palette: what fits the board, with the reason a card cannot be added now.
        Palette =
        [
            .. catalog.CompatibleWith(configuration.BoardKey)
                .Where(card => board is null || !board.PlanarList.Contains(card.Id, StringComparer.OrdinalIgnoreCase))
                .Select(card =>
                {
                    EditResult dry = ConfigurationEdits.Place(catalog, configuration, card.Id);
                    return new ConfigPaletteItem(card.Id, ConfigurationWorkflow.CardName(card, Text), Text(card.Description), Text("Configurator_Category_" + card.Category),
                        dry.Ok ? string.Empty : ReasonText(dry.Error));
                }),
        ];
        SelectedPaletteItem = Palette.FirstOrDefault(item => item.CardId == SelectedPaletteItem?.CardId);

        ConfigurationValidation validation = new ConfigurationValidator(catalog).Validate(configuration);
        Issues =
        [
            .. validation.Issues.Select(issue => new ConfigIssueItem(issue.Severity == ConfigurationIssueSeverity.Error,
                Text(issue.Severity == ConfigurationIssueSeverity.Error ? "Configurator_Error" : "Configurator_Warning"),
                ConfigurationWorkflow.IssueMessage(catalog, issue, Text), issue.SlotId, issue.ComponentId)),
        ];
        int errors = validation.Issues.Count(issue => issue.Severity == ConfigurationIssueSeverity.Error);
        ValidityText = validation.IsValid
            ? Text("Configurator_Valid")
            : _localization.Format("Configurator_Invalid", errors);

        HashSet<string> taken = [.. configuration.Components.Where(item => item.SlotId is not null).Select(item => item.SlotId!)];
        List<string> free = [.. (board?.Slots ?? []).Where(slot => !taken.Contains(slot.Id)).Select(slot => SlotText(slot, Text))];
        FreeSlotsText = free.Count == 0 ? Text("Configurator_NoFreeSlots") : _localization.Format("Configurator_FreeSlots", string.Join(", ", free));

        MachineConfiguration? active = controller.ActiveConfiguration;
        ResetPending = active is not null && ConfigurationFile.Serialize(active) != ConfigurationFile.Serialize(configuration);
        RefusalText = controller.ConfigurationRefusal ?? string.Empty;
        StatusText = active is null ? Text("Configurator_StatusOff")
            : ResetPending ? Text("Configurator_StatusPending")
            : Text("Configurator_StatusCurrent");
        OnPropertyChanged(nameof(CurrentConfiguration));
    }

    private ConfigSlotRowViewModel Row(ConfigurationCatalog catalog, BoardSpec? board, SlotSpec? slot, PlacedComponent? placed, Func<string, string> text)
    {
        string slotText = slot is null ? text("Configurator_OnBoard") : SlotText(slot, text);
        string busText = slot is null ? string.Empty : text("Configurator_Bus_" + slot.Bus);
        if (placed is null)
        {
            return new ConfigSlotRowViewModel(slot?.Id, slotText, busText, null, text("Configurator_EmptySlot"), string.Empty, string.Empty, false, [], [], RemoveRow);
        }

        ComponentDescriptor? card = catalog.Component(placed.ComponentId);
        if (card is null)
        {
            return new ConfigSlotRowViewModel(slot?.Id, slotText, busText, placed.ComponentId, placed.ComponentId, string.Empty, string.Empty, false, [], [], RemoveRow);
        }

        List<ConfigJumperViewModel> jumpers = [];
        foreach (JumperSpec jumper in card.JumperList)
        {
            List<ConfigChoice> options = [.. jumper.Options.Select(option => new ConfigChoice(option.Value, option.Label))];
            string chosen = PlacedSettings.Chosen(jumper, placed.Settings).Value;
            jumpers.Add(new ConfigJumperViewModel(jumper.Key, text(jumper.Label), options, options.FirstOrDefault(item => item.Value == chosen), OnJumperChanged));
        }

        List<ConfigConnectorViewModel> connectors = [];
        foreach (AttachmentPointSpec point in card.Points)
        {
            List<ConfigChoice> devices = [new ConfigChoice(string.Empty, text("Configurator_NoDevice")), .. catalog.CompatibleWith(card.Id, point.Id).Select(device => new ConfigChoice(device.Id, text(device.Caption)))];
            string attached = placed.Attachments is not null && placed.Attachments.TryGetValue(point.Id, out PlacedAttachment? found) ? found.AttachmentId : string.Empty;
            connectors.Add(new ConfigConnectorViewModel(point.Id, point.Label, devices, devices.FirstOrDefault(item => item.Value == attached) ?? devices[0], OnConnectorChanged));
        }

        bool builtIn = board is not null && board.PlanarList.Contains(card.Id, StringComparer.OrdinalIgnoreCase);
        return new ConfigSlotRowViewModel(slot?.Id, slotText, busText, card.Id, ConfigurationWorkflow.CardName(card, text), text(card.Description),
            ResourcesText(card, placed, text), !builtIn, jumpers, connectors, RemoveRow);
    }

    private static string SlotText(SlotSpec slot, Func<string, string> text)
    {
        string digits = new([.. slot.Id.Where(char.IsAsciiDigit)]);
        return digits.Length == 0 ? slot.Label : string.Format(CultureInfo.CurrentCulture, text("Configurator_SlotFormat"), digits);
    }

    private string ReasonText(string? code)
    {
        string key = "Configurator_Place_" + code;
        string text = _localization.GetString(key);
        return text == key ? code ?? string.Empty : text;
    }

    /// <summary>Ports and memory as hex ranges, IRQ and DMA as numbers, from the card's fixed resources and its chosen jumper options.</summary>
    private static string ResourcesText(ComponentDescriptor card, PlacedComponent placed, Func<string, string> text)
    {
        List<ResourceClaim> claims = [.. PlacedSettings.Claims(card, placed)];
        List<string> parts = [];
        AddPart(parts, text("Configurator_Io"), claims.Where(claim => claim.Kind == ResourceKind.PortRange).Select(claim => ConfigurationWorkflow.Range(claim.Start, claim.End)));
        AddPart(parts, text("Configurator_Irq"), claims.Where(claim => claim.Kind == ResourceKind.Irq).Select(claim => claim.Start.ToString(CultureInfo.InvariantCulture)));
        AddPart(parts, text("Configurator_Dma"), claims.Where(claim => claim.Kind == ResourceKind.Dma).Select(claim => claim.Start.ToString(CultureInfo.InvariantCulture)));
        AddPart(parts, text("Configurator_Memory"), claims.Where(claim => claim.Kind == ResourceKind.Memory).Select(claim => ConfigurationWorkflow.Range(claim.Start, claim.End)));
        return string.Join("; ", parts);
    }

    private static void AddPart(List<string> parts, string label, IEnumerable<string> values)
    {
        string joined = string.Join(", ", values);
        if (joined.Length > 0)
        {
            parts.Add($"{label}: {joined}");
        }
    }

    private void RebuildLibrary()
    {
        if (_store is null || _controller is not { } controller)
        {
            Profiles = [];
            return;
        }

        string? keep = SelectedProfile?.Id;
        Profiles =
        [
            .. _store.All
                .Where(item => controller.Catalog.Board(item.BoardKey) is not null)
                .Select(item => new ConfigProfileItem(item.Id, item.Name, controller.Catalog.Board(item.BoardKey)!.DisplayName, item.BuiltIn)),
        ];
        SelectedProfile = Profiles.FirstOrDefault(item => item.Id == keep);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Configurator applied configuration '{ConfigurationId}'.")]
    private partial void LogApplied(string configurationId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Configurator: configuration '{ConfigurationId}' refused: {Reason}")]
    private partial void LogRefused(string configurationId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Configurator could not open machine '{Machine}'.")]
    private partial void LogOpenFailed(string machine, Exception exception);
}
