using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Services;
using ResourceClaim = WpfApp4.Emu.Abstractions.Configuration.ResourceClaim;
using ResourceKind = WpfApp4.Emu.Abstractions.Configuration.ResourceKind;

namespace WpfApp4.ViewModels;

/// <summary>One choice of a combo box: the stored value and what the user reads.</summary>
public sealed record ConfigChoice(string Value, string Label, string? Detail = null)
{
    public override string ToString() => Label;
}

/// <summary>A jumper of the selected card; picking an option edits the configuration through the editor.</summary>
public sealed partial class ConfigJumperViewModel : ObservableObject
{
    private readonly Action<ConfigJumperViewModel>? _changed;

    public ConfigJumperViewModel(string key, string label, IReadOnlyList<ConfigChoice> options, ConfigChoice? selected, Action<ConfigJumperViewModel> changed)
    {
        Key = key;
        Label = label;
        Options = options;
        Selected = selected;
        _changed = changed;
    }

    public string Key { get; }

    public string Label { get; }

    public IReadOnlyList<ConfigChoice> Options { get; }

    [ObservableProperty]
    public partial ConfigChoice? Selected { get; set; }

    partial void OnSelectedChanged(ConfigChoice? value)
    {
        if (value is not null)
        {
            _changed?.Invoke(this);
        }
    }

}

/// <summary>A board parameter (cpu, bios ...); same behaviour as a jumper.</summary>
public sealed partial class ConfigParameterViewModel : ObservableObject
{
    private readonly Action<ConfigParameterViewModel>? _changed;

    public ConfigParameterViewModel(string key, string label, IReadOnlyList<ConfigChoice> options, ConfigChoice? selected, Action<ConfigParameterViewModel> changed)
    {
        Key = key;
        Label = label;
        Options = options;
        Selected = selected;
        _changed = changed;
    }

    public string Key { get; }

    public string Label { get; }

    public IReadOnlyList<ConfigChoice> Options { get; }

    [ObservableProperty]
    public partial ConfigChoice? Selected { get; set; }

    partial void OnSelectedChanged(ConfigChoice? value)
    {
        OnPropertyChanged(nameof(SelectedStatus));
        if (value is not null)
        {
            _changed?.Invoke(this);
        }
    }

    public string? SelectedStatus => Selected?.Detail;
}

/// <summary>A group of board parameters shown together under a <see cref="ParameterGroup"/> header.</summary>
public sealed record ParameterGroupViewModel(string Key, string Header, IReadOnlyList<ConfigParameterViewModel> Parameters);

/// <summary>A connector of the selected card with the devices it takes; the first choice (empty value) means "nothing connected".</summary>
public sealed partial class ConfigConnectorViewModel : ObservableObject
{
    private readonly Action<ConfigConnectorViewModel>? _changed;

    public ConfigConnectorViewModel(string id, string label, IReadOnlyList<ConfigChoice> devices, ConfigChoice? selected, Action<ConfigConnectorViewModel> changed)
    {
        Id = id;
        Label = label;
        Devices = devices;
        Selected = selected;
        _changed = changed;
    }

    public string Id { get; }

    public string Label { get; }

    public IReadOnlyList<ConfigChoice> Devices { get; }

    [ObservableProperty]
    public partial ConfigChoice? Selected { get; set; }

    partial void OnSelectedChanged(ConfigChoice? value)
    {
        if (value is not null)
        {
            _changed?.Invoke(this);
        }
    }
}

/// <summary>A slot of the board (or a part built into it) with the card in it.</summary>
public sealed partial class ConfigSlotRowViewModel : ObservableObject
{
    private readonly Action<ConfigSlotRowViewModel> _remove;

    public ConfigSlotRowViewModel(
        string? slotId,
        string slotText,
        string busText,
        string? cardId,
        string cardName,
        string description,
        string resourcesText,
        bool canRemove,
        IReadOnlyList<ConfigJumperViewModel> jumpers,
        IReadOnlyList<ConfigConnectorViewModel> connectors,
        Action<ConfigSlotRowViewModel> remove,
        bool hasConflict = false)
    {
        SlotId = slotId;
        SlotText = slotText;
        BusText = busText;
        CardId = cardId;
        CardName = cardName;
        Description = description;
        ResourcesText = resourcesText;
        CanRemove = canRemove;
        Jumpers = jumpers;
        Connectors = connectors;
        _remove = remove;
        HasConflict = hasConflict;
    }

    public string? SlotId { get; }

    public string SlotText { get; }

    public string BusText { get; }

    /// <summary>Null for an empty slot.</summary>
    public string? CardId { get; }

    public string CardName { get; }

    public string Description { get; }

    public string ResourcesText { get; }

    public bool IsEmpty => CardId is null;

    public bool CanRemove { get; }

    public bool HasConflict { get; }

    public IReadOnlyList<ConfigJumperViewModel> Jumpers { get; }

    public IReadOnlyList<ConfigConnectorViewModel> Connectors { get; }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove() => _remove(this);
}

/// <summary>A card that can be put on the board; <see cref="AvailabilityText"/> says why it cannot be put there now (empty when it can).</summary>
public sealed record ConfigPaletteItem(string CardId, string Name, string Description, string Category, string AvailabilityText)
{
    public bool CanAdd => string.IsNullOrEmpty(AvailabilityText);
}

/// <summary>An issue of the validator in the user's language.</summary>
public sealed record ConfigIssueItem(bool IsError, string SeverityText, string Text, string? SlotId, string? ComponentId);

/// <summary>
/// Shared configuration editor view model used by both <c>ConfiguratorViewModel</c> and <c>PcViewModel</c>.
/// Every edit goes through <see cref="ConfigurationWorkflow"/> and <see cref="ConfigurationEdits"/> (the same path as MCP).
/// </summary>
public sealed partial class MachineConfigurationEditorViewModel : ObservableObject, IDisposable
{
    private readonly ILocalizationService _localization;
    private readonly IProfileVerificationService? _verification;
    private IEmulatorRuntimeController? _machine;
    private IEmulatorConfigurationController? _controller;
    private INotifyPropertyChanged? _watched;
    private MachineConfiguration? _lastPaletteConfiguration;
    private CultureInfo? _lastPaletteCulture;
    private bool _building;
    private bool _editing;
    private bool _disposed;

    public MachineConfigurationEditorViewModel(ILocalizationService localization, IProfileVerificationService? verification = null)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _localization = localization;
        _verification = verification;
        _localization.LanguageChanged += OnLanguageChanged;
    }

    public bool HasMachine => _controller is not null;

    public bool HasVerification => _verification is not null;

    [ObservableProperty]
    public partial bool IsProfileVerified { get; set; }

    [ObservableProperty]
    public partial string ProfileVerificationText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfigurationName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BoardName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ConfigChoice> Presets { get; set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyPresetCommand))]
    public partial ConfigChoice? SelectedPreset { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Parameters))]
    public partial IReadOnlyList<ConfigParameterViewModel> BoardParameters { get; set; } = [];

    public IReadOnlyList<ConfigParameterViewModel> Parameters => BoardParameters;

    [ObservableProperty]
    public partial IReadOnlyList<ParameterGroupViewModel> ParameterGroups { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<BoardSpec> AvailableBoards { get; set; } = [];

    [ObservableProperty]
    public partial BoardSpec? SelectedBoard { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSlots))]
    public partial IReadOnlyList<ConfigSlotRowViewModel> Rows { get; set; } = [];

    public bool HasSlots => Rows.Count > 0 || Palette.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedRow))]
    public partial ConfigSlotRowViewModel? SelectedSlot { get; set; }

    public ConfigSlotRowViewModel? SelectedRow
    {
        get => SelectedSlot;
        set => SelectedSlot = value;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSlots))]
    public partial IReadOnlyList<ConfigPaletteItem> Palette { get; set; } = [];

    [ObservableProperty]
    public partial ConfigPaletteItem? SelectedPaletteItem { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ConfigIssueItem> Issues { get; set; } = [];

    [ObservableProperty]
    public partial bool IsValid { get; set; } = true;

    [ObservableProperty]
    public partial string ValidityText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FreeSlotsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ResetPending { get; set; }

    /// <summary>Why the machine refused the last start or reset from this configuration (its own text), or empty.</summary>
    [ObservableProperty]
    public partial string RefusalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool MessageIsError { get; set; }

    /// <summary>The edited machine's configuration, or null without a machine.</summary>
    public MachineConfiguration? CurrentConfiguration => _controller?.Configuration;

    public event Action<string>? ConfigurationApplied;

    public event Action<string, string>? ConfigurationApplyRefused;

    public void Attach(IEmulatorRuntimeController? machine, IEmulatorConfigurationController? controller)
    {
        if (ReferenceEquals(_machine, machine) && ReferenceEquals(_controller, controller))
        {
            return;
        }

        Unwatch();
        _machine = machine;
        _controller = controller;
        _lastPaletteConfiguration = null;
        _watched = _controller as INotifyPropertyChanged;
        if (_watched is not null)
        {
            _watched.PropertyChanged += OnControllerChanged;
        }

        OnPropertyChanged(nameof(HasMachine));
        SelectedSlot = null;
        Rebuild();
        ApplyPresetCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void AddCard()
    {
        if (_controller is not { } controller || SelectedPaletteItem is not { } item)
        {
            return;
        }

        // A free slot picked in the list takes the card; otherwise the first free slot that fits.
        string? slot = SelectedSlot is { IsEmpty: true, SlotId: { } picked } ? picked : null;
        Edit("place", () => ConfigurationEdits.Place(controller.Catalog, controller.Configuration, item.CardId, slot));
    }

    [RelayCommand]
    private void RemoveSelectedCard()
    {
        if (SelectedSlot is { CanRemove: true } row)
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

        string configId = controller.Configuration.Id;
        try
        {
            string? note = ConfigurationWorkflow.Apply(machine, controller, _localization.GetString);
            Rebuild();
            SetInfo(note is null
                ? _localization.GetString("Configurator_Applied")
                : _localization.GetString("Configurator_AppliedPoweredOff"));
            ConfigurationApplied?.Invoke(configId);
        }
        catch (InvalidOperationException exception)
        {
            // The text is the validator's errors or the machine's own refusal.
            Rebuild();
            SetError(exception.Message);
            ConfigurationApplyRefused?.Invoke(configId, exception.Message);
        }
    }

    private bool CanApplyPreset() => _machine is not null && _controller is not null && SelectedPreset is not null;

    [RelayCommand(CanExecute = nameof(CanApplyPreset))]
    private void ApplyPreset()
    {
        if (_machine is not { } machine || _controller is not { } controller || SelectedPreset is not { } choice)
        {
            return;
        }

        MachineConfiguration? preset = controller.Catalog.Presets.FirstOrDefault(
            item => string.Equals(item.Id, choice.Value, StringComparison.OrdinalIgnoreCase));
        if (preset is null)
        {
            return;
        }

        try
        {
            RunStoring(() => ConfigurationWorkflow.Store(controller, preset));
            Apply();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            Rebuild();
            SetError(exception.Message);
        }
    }

    /// <summary>Switches the edited configuration to another board in the catalog when multiple boards exist.</summary>
    public bool ChangeBoard(string boardKey)
    {
        if (_controller is not { } controller)
        {
            return false;
        }

        BoardSpec? target = controller.Catalog.Board(boardKey);
        if (target is null)
        {
            return false;
        }

        MachineConfiguration current = controller.Configuration;
        if (string.Equals(current.BoardKey, target.Key, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        HashSet<string> compatible = [.. controller.Catalog.CompatibleWith(target.Key).Select(card => card.Id)];
        List<PlacedComponent> kept = [.. current.Components.Where(item => compatible.Contains(item.ComponentId))];
        Dictionary<string, string> parameters = new(StringComparer.Ordinal);
        foreach (ParameterSpec parameter in target.ParameterList)
        {
            parameters[parameter.Key] = parameter.Default;
        }

        MachineConfiguration updated = current with
        {
            BoardKey = target.Key,
            Components = kept,
            Parameters = parameters.Count == 0 ? null : parameters,
        };
        RunStoring(() => ConfigurationWorkflow.Store(controller, updated));
        return true;
    }

    partial void OnSelectedBoardChanged(BoardSpec? value)
    {
        if (!_building && value is not null)
        {
            _ = ChangeBoard(value.Key);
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
            SetInfo(_localization.GetString("Configurator_Reverted"));
        }
        catch (InvalidOperationException exception)
        {
            SetError(exception.Message);
        }
    }

    /// <summary>The machine raises a change for its own store; the editor rebuilds once, afterwards.</summary>
    public void RunStoring(Action store)
    {
        ArgumentNullException.ThrowIfNull(store);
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

    public void SetInfo(string text)
    {
        Message = text;
        MessageIsError = false;
    }

    public void SetError(string text)
    {
        Message = text;
        MessageIsError = true;
    }

    public void Rebuild()
    {
        _building = true;
        try
        {
            RebuildCore();
        }
        finally
        {
            _building = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Unwatch();
        _localization.LanguageChanged -= OnLanguageChanged;
    }

    private void RebuildCore()
    {
        string Text(string key) => _localization.GetString(key);
        if (_controller is not { } controller)
        {
            IsProfileVerified = false;
            ProfileVerificationText = string.Empty;
            _lastPaletteConfiguration = null;
            Rows = [];
            Palette = [];
            Issues = [];
            BoardParameters = [];
            ParameterGroups = [];
            AvailableBoards = [];
            SelectedBoard = null;
            Presets = [];
            SelectedPreset = null;
            ConfigurationName = string.Empty;
            BoardName = string.Empty;
            IsValid = true;
            ValidityText = string.Empty;
            FreeSlotsText = string.Empty;
            StatusText = string.Empty;
            RefusalText = string.Empty;
            ResetPending = false;
            OnPropertyChanged(nameof(CurrentConfiguration));
            return;
        }

        ConfigurationCatalog catalog = controller.Catalog;
        MachineConfiguration configuration = controller.Configuration;
        BoardSpec? board = catalog.Board(configuration.BoardKey);
        ConfigurationName = configuration.Name;
        BoardName = board?.DisplayName ?? configuration.BoardKey;

        string? keepPreset = SelectedPreset?.Value;
        Presets =
        [
            .. catalog.Presets.Select(preset =>
            {
                string key = "PcPreset_" + preset.Id;
                string label = Text(key);
                return new ConfigChoice(preset.Id, label == key ? preset.Name : label);
            }),
        ];
        SelectedPreset = Presets.FirstOrDefault(item => string.Equals(item.Value, keepPreset, StringComparison.OrdinalIgnoreCase))
            ?? Presets.FirstOrDefault(item => string.Equals(item.Value, configuration.Id, StringComparison.OrdinalIgnoreCase));
        IReadOnlyList<ParameterSpec> boardSpecs = board?.ParameterList ?? [];
        BoardParameters =
        [
            .. boardSpecs.Select(parameter =>
            {
                List<ConfigChoice> options = parameter.Kind == ParameterKind.RomSet
                    ? [.. (board?.RomSetList ?? []).Select(set => RomChoice(set, controller.RomSets, configuration.BoardKey))]
                    : [.. parameter.Options.Select(option => new ConfigChoice(option.Value, Text(option.Label)))];
                string chosen = configuration.Parameter(parameter.Key, parameter.Default) ?? parameter.Default;
                return new ConfigParameterViewModel(parameter.Key, Text(parameter.Label), options, options.FirstOrDefault(item => item.Value == chosen), OnParameterChanged);
            }),
        ];
        List<ParameterGroupViewModel> groups = [];
        foreach ((string key, string header) in ParameterGroup.All)
        {
            List<ConfigParameterViewModel> items = [];
            for (int i = 0; i < boardSpecs.Count; i++)
            {
                if (string.Equals(ParameterGroup.Of(boardSpecs[i]), key, StringComparison.Ordinal))
                {
                    items.Add(BoardParameters[i]);
                }
            }

            if (items.Count > 0)
            {
                groups.Add(new ParameterGroupViewModel(key, header, items));
            }
        }

        ParameterGroups = groups;
        AvailableBoards = catalog.Boards.Count > 1 ? catalog.Boards : [];
        SelectedBoard = board;

        ConfigurationValidation validation = new ConfigurationValidator(catalog).Validate(configuration);
        ProfileVerification? verification = _verification?.Inspect(catalog, configuration);
        IsProfileVerified = validation.IsValid && verification?.IsVerified == true;
        ProfileVerificationText = IsProfileVerified
            ? _localization.Format("Configurator_ProfileVerified", verification!.Timing ?? string.Empty)
            : Text("Configurator_ProfileUnverified");
        Issues =
        [
            .. validation.Issues.Select(issue => new ConfigIssueItem(issue.Severity == ConfigurationIssueSeverity.Error,
                Text(issue.Severity == ConfigurationIssueSeverity.Error ? "Configurator_Error" : "Configurator_Warning"),
                ConfigurationWorkflow.IssueMessage(catalog, issue, Text), issue.SlotId, issue.ComponentId)),
        ];
        IsValid = validation.IsValid;
        int errors = validation.Issues.Count(issue => issue.Severity == ConfigurationIssueSeverity.Error);
        ValidityText = validation.IsValid
            ? Text("Configurator_Valid")
            : _localization.Format("Configurator_Invalid", errors);

        // Rows: every slot (with its card or empty), then the parts that have no slot (built into the board, coprocessor...).
        string? keepSlot = SelectedSlot?.SlotId;
        string? keepCard = SelectedSlot?.CardId;
        List<ConfigSlotRowViewModel> rows = [];
        HashSet<PlacedComponent> shown = [];
        foreach (SlotSpec slot in board?.Slots ?? [])
        {
            PlacedComponent? placed = configuration.Components.FirstOrDefault(item => item.SlotId == slot.Id);
            if (placed is not null)
            {
                _ = shown.Add(placed);
            }

            rows.Add(BuildRow(catalog, configuration, board!, slot, placed, validation, Text));
        }

        foreach (PlacedComponent placed in configuration.Components.Where(item => !shown.Contains(item)))
        {
            rows.Add(BuildRow(catalog, configuration, board, null, placed, validation, Text));
        }

        Rows = rows;
        SelectedSlot = rows.FirstOrDefault(item => item.SlotId == keepSlot && item.CardId == keepCard && (keepSlot is not null || keepCard is not null))
            ?? rows.FirstOrDefault(item => item.SlotId is not null && item.SlotId == keepSlot);

        // Card palette: recompute only when configuration reference or UI culture changed.
        CultureInfo currentCulture = CultureInfo.CurrentUICulture;
        if (!ReferenceEquals(_lastPaletteConfiguration, configuration) || !Equals(_lastPaletteCulture, currentCulture))
        {
            _lastPaletteConfiguration = configuration;
            _lastPaletteCulture = currentCulture;
            Palette =
            [
                .. catalog.CompatibleWith(configuration.BoardKey)
                    .Where(card => board is null || !board.PlanarList.Contains(card.Id, StringComparer.OrdinalIgnoreCase))
                    .Select(card =>
                    {
                        EditResult dry = ConfigurationEdits.Place(catalog, configuration, card.Id);
                        return new ConfigPaletteItem(
                            card.Id,
                            ConfigurationWorkflow.CardName(card, Text, configuration, board),
                            Text(card.Description),
                            Text("Configurator_Category_" + card.Category),
                            dry.Ok ? string.Empty : ReasonText(dry.Error));
                    }),
            ];
            SelectedPaletteItem = Palette.FirstOrDefault(item => item.CardId == SelectedPaletteItem?.CardId);
        }

        HashSet<string> taken = [.. configuration.Components.Where(item => item.SlotId is not null).Select(item => item.SlotId!)];
        List<string> free = [.. (board?.Slots ?? []).Where(slot => !taken.Contains(slot.Id)).Select(slot => FormatSlot(slot, Text))];
        FreeSlotsText = free.Count == 0 ? Text("Configurator_NoFreeSlots") : _localization.Format("Configurator_FreeSlots", string.Join(", ", free));

        MachineConfiguration? active = controller.ActiveConfiguration;
        ResetPending = active is not null && !AreConfigurationsEqual(active, configuration);
        RefusalText = controller.ConfigurationRefusal ?? string.Empty;
        StatusText = active is null ? Text("Configurator_StatusOff")
            : ResetPending ? Text("Configurator_StatusPending")
            : Text("Configurator_StatusCurrent");
        OnPropertyChanged(nameof(CurrentConfiguration));
    }

    private ConfigSlotRowViewModel BuildRow(
        ConfigurationCatalog catalog,
        MachineConfiguration configuration,
        BoardSpec? board,
        SlotSpec? slot,
        PlacedComponent? placed,
        ConfigurationValidation validation,
        Func<string, string> text)
    {
        string slotText = slot is null ? text("Configurator_OnBoard") : FormatSlot(slot, text);
        string busText = slot is null ? string.Empty : text("Configurator_Bus_" + slot.Bus);
        if (placed is null)
        {
            return new ConfigSlotRowViewModel(slot?.Id, slotText, busText, null, text("Configurator_EmptySlot"), string.Empty, string.Empty, false, [], [], RemoveRow);
        }

        bool hasConflict = HasComponentConflict(validation, slot?.Id, placed.ComponentId);
        ComponentDescriptor? card = catalog.Component(placed.ComponentId);
        if (card is null)
        {
            return new ConfigSlotRowViewModel(slot?.Id, slotText, busText, placed.ComponentId, placed.ComponentId, string.Empty, string.Empty, false, [], [], RemoveRow, hasConflict);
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
            List<ConfigChoice> devices =
            [
                new ConfigChoice(string.Empty, text("Configurator_NoDevice")),
                .. catalog.CompatibleWith(card.Id, point.Id).Select(device => new ConfigChoice(device.Id, text(device.Caption))),
            ];
            string attached = placed.Attachments is not null && placed.Attachments.TryGetValue(point.Id, out PlacedAttachment? found) ? found.AttachmentId : string.Empty;
            connectors.Add(new ConfigConnectorViewModel(point.Id, point.Label, devices, devices.FirstOrDefault(item => item.Value == attached) ?? devices[0], OnConnectorChanged));
        }

        bool builtIn = board is not null && board.PlanarList.Contains(card.Id, StringComparer.OrdinalIgnoreCase);
        return new ConfigSlotRowViewModel(
            slot?.Id,
            slotText,
            busText,
            card.Id,
            ConfigurationWorkflow.CardName(card, text, configuration, board),
            text(card.Description),
            FormatResources(card, placed, text),
            !builtIn,
            jumpers,
            connectors,
            RemoveRow,
            hasConflict);
    }

    internal static bool HasComponentConflict(ConfigurationValidation validation, string? slotId, string? componentId)
    {
        foreach (ConfigurationIssue issue in validation.Issues)
        {
            if (issue.Severity != ConfigurationIssueSeverity.Error)
            {
                continue;
            }

            if (slotId is not null && string.Equals(issue.SlotId, slotId, StringComparison.Ordinal))
            {
                return true;
            }

            if (issue.SlotId is null && componentId is not null && string.Equals(issue.ComponentId, componentId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string FormatSlot(SlotSpec slot, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(text);
        string digits = new([.. slot.Id.Where(char.IsAsciiDigit)]);
        return digits.Length == 0 ? slot.Label : string.Format(CultureInfo.CurrentCulture, text("Configurator_SlotFormat"), digits);
    }

    /// <summary>Ports and memory as hex ranges, IRQ and DMA as numbers, from the card's fixed resources and its chosen jumper options.</summary>
    public static string FormatResources(ComponentDescriptor card, PlacedComponent placed, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(text);
        List<ResourceClaim> claims = [.. PlacedSettings.Claims(card, placed)];
        List<string> parts = [];
        AddPart(parts, text("Configurator_Io"), claims.Where(claim => claim.Kind == ResourceKind.PortRange).Select(claim => ConfigurationWorkflow.Range(claim.Start, claim.End)));
        AddPart(parts, text("Configurator_Irq"), claims.Where(claim => claim.Kind == ResourceKind.Irq).Select(claim => claim.Start.ToString(CultureInfo.InvariantCulture)));
        AddPart(parts, text("Configurator_Dma"), claims.Where(claim => claim.Kind == ResourceKind.Dma).Select(claim => claim.Start.ToString(CultureInfo.InvariantCulture)));
        AddPart(parts, text("Configurator_Memory"), claims.Where(claim => claim.Kind == ResourceKind.Memory).Select(claim => ConfigurationWorkflow.Range(claim.Start, claim.End)));
        return string.Join("; ", parts);
    }

    public static bool AreConfigurationsEqual(MachineConfiguration? a, MachineConfiguration? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a is null || b is null)
        {
            return false;
        }

        if (!string.Equals(a.Id, b.Id, StringComparison.Ordinal)
            || !string.Equals(a.Name, b.Name, StringComparison.Ordinal)
            || !string.Equals(a.BoardKey, b.BoardKey, StringComparison.Ordinal)
            || !DictionariesEqual(a.Parameters, b.Parameters)
            || a.Components.Count != b.Components.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Components.Count; i++)
        {
            PlacedComponent ca = a.Components[i];
            PlacedComponent cb = b.Components[i];
            if (!string.Equals(ca.ComponentId, cb.ComponentId, StringComparison.Ordinal)
                || !string.Equals(ca.SlotId, cb.SlotId, StringComparison.Ordinal)
                || !DictionariesEqual(ca.Settings, cb.Settings)
                || !AttachmentsEqual(ca.Attachments, cb.Attachments))
            {
                return false;
            }
        }

        return true;
    }

    private static bool DictionariesEqual(IReadOnlyDictionary<string, string>? a, IReadOnlyDictionary<string, string>? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a is null || b is null || a.Count != b.Count)
        {
            return false;
        }

        foreach ((string key, string value) in a)
        {
            if (!b.TryGetValue(key, out string? other) || !string.Equals(value, other, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AttachmentsEqual(IReadOnlyDictionary<string, PlacedAttachment>? a, IReadOnlyDictionary<string, PlacedAttachment>? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a is null || b is null || a.Count != b.Count)
        {
            return false;
        }

        foreach ((string key, PlacedAttachment value) in a)
        {
            if (!b.TryGetValue(key, out PlacedAttachment? other)
                || !string.Equals(value.AttachmentId, other.AttachmentId, StringComparison.Ordinal)
                || !DictionariesEqual(value.Settings, other.Settings))
            {
                return false;
            }
        }

        return true;
    }

    private static void AddPart(List<string> parts, string label, IEnumerable<string> values)
    {
        string joined = string.Join(", ", values);
        if (joined.Length > 0)
        {
            parts.Add($"{label}: {joined}");
        }
    }

    private string ReasonText(string? code)
    {
        string key = "Configurator_Place_" + code;
        string text = _localization.GetString(key);
        return text == key ? code ?? string.Empty : text;
    }

    private ConfigChoice RomChoice(RomSetSpec set, IRomSetCatalog? catalog, string board)
    {
        RomSetStatus? status = catalog?.Check(board, set.Id);
        if (status is null) return new(set.Id, set.Label, _localization.GetString("Configurator_RomUnknown"));
        if (status.IsAvailable) return new(set.Id, "✓ " + set.Label, _localization.GetString("Configurator_RomAvailable"));
        string missing = string.Join(", ", set.Files.Where(file => status.Missing.Contains(file.Role))
            .Select(file => string.Join(" / ", file.Paths)));
        return new(set.Id, "✗ " + set.Label, _localization.Format("Configurator_RomMissing", missing));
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
        if (_building || _controller is not { } controller || SelectedSlot is not { CardId: { } cardId } row || jumper.Selected is not { } option)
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
        if (_building || _controller is not { } controller || SelectedSlot is not { CardId: { } cardId } row || connector.Selected is not { } device)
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
            SetError(_localization.Format("Configurator_EditRefused", exception.Message));
        }
    }

    private void OnControllerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_editing && e.PropertyName is nameof(IEmulatorConfigurationController.Configuration) or nameof(IEmulatorConfigurationController.ActiveConfiguration) or null or "")
        {
            Rebuild();
        }
    }

    private void OnLanguageChanged(object? sender, CultureInfo culture) => Rebuild();

    private void Unwatch()
    {
        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnControllerChanged;
            _watched = null;
        }
    }
}
