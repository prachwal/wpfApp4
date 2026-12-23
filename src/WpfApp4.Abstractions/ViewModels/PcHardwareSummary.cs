using System.Globalization;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>An attached device shown inside a <see cref="HardwareSummaryCard"/>.</summary>
public sealed record HardwareSummaryAttachment(string PointLabel, string DeviceName);

/// <summary>One slotted or onboard hardware card shown in <see cref="PcHardwareSummary"/>.</summary>
public sealed record HardwareSummaryCard(
    string SlotText,
    string Title,
    string Details,
    IReadOnlyList<HardwareSummaryAttachment> Attachments,
    bool HasConflict = false);

/// <summary>
/// Lightweight hardware overview model (<c>PcSummary</c>) for collapsed expander badges and the hardware summary card.
/// </summary>
public sealed record PcHardwareSummary(
    string Title,
    string BoardName,
    string MemoryAndClock,
    IReadOnlyList<HardwareSummaryCard> Cards,
    IReadOnlyList<string> Onboard,
    IReadOnlyList<SwitchSummaryItem> Switches,
    string Status,
    string CompactBadge,
    bool HasIssues)
{
    public static PcHardwareSummary Empty { get; } = new(
        string.Empty,
        string.Empty,
        string.Empty,
        [],
        [],
        [],
        string.Empty,
        string.Empty,
        false);

    public static PcHardwareSummary Build(
        ConfigurationCatalog catalog,
        MachineConfiguration configuration,
        ConfigurationValidation validation,
        Func<string, string> text,
        bool resetPending,
        bool isPoweredOn,
        IReadOnlyList<SwitchSummaryItem>? switches = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(validation);
        ArgumentNullException.ThrowIfNull(text);

        BoardSpec? board = catalog.Board(configuration.BoardKey);
        string boardName = board?.DisplayName ?? configuration.BoardKey;
        int ramKb = (int)(configuration.NumberParameter(MachineConfiguration.RamParameter) ?? board?.DefaultRamKb ?? 0);
        long clockHz = configuration.NumberParameter(MachineConfiguration.ClockParameter) ?? board?.DefaultClockHz ?? 0;
        string memText = FormatMemory(ramKb);
        string clockText = string.Create(CultureInfo.InvariantCulture, $"{clockHz / 1_000_000.0:0.##} MHz");
        string memoryAndClock = string.IsNullOrEmpty(memText) ? clockText : $"{memText} · {clockText}";

        List<HardwareSummaryCard> cards = [];
        List<string> onboard = [];
        HashSet<PlacedComponent> shown = [];

        foreach (SlotSpec slot in board?.Slots ?? [])
        {
            PlacedComponent? placed = configuration.Components.FirstOrDefault(item => item.SlotId == slot.Id);
            if (placed is null)
            {
                continue;
            }

            _ = shown.Add(placed);
            cards.Add(BuildCard(catalog, configuration, board, MachineConfigurationEditorViewModel.FormatSlot(slot, text), slot.Id, placed, validation, text));
        }

        foreach (PlacedComponent placed in configuration.Components)
        {
            if (shown.Contains(placed))
            {
                continue;
            }

            ComponentDescriptor? card = catalog.Component(placed.ComponentId);
            bool isPlanar = board is not null && board.PlanarList.Contains(placed.ComponentId, StringComparer.OrdinalIgnoreCase);
            if (isPlanar && card is not null)
            {
                onboard.Add(ConfigurationWorkflow.CardName(card, text, configuration, board));
                continue;
            }

            cards.Add(BuildCard(catalog, configuration, board, text("Configurator_OnBoard"), placed.SlotId, placed, validation, text));
        }

        int errors = validation.Issues.Count(issue => issue.Severity == ConfigurationIssueSeverity.Error);
        string status = errors > 0
            ? string.Format(CultureInfo.CurrentCulture, text("Configurator_Invalid"), errors)
            : resetPending ? text("Configurator_StatusPending")
            : isPoweredOn ? text("Configurator_StatusCurrent")
            : text("Configurator_StatusOff");

        string shortBoard = ShortBoardName(boardName, configuration.BoardKey);
        string compactBadge = string.IsNullOrEmpty(memText) ? shortBoard : $"{shortBoard} · {memText}";

        return new PcHardwareSummary(
            configuration.Name,
            boardName,
            memoryAndClock,
            cards,
            onboard,
            switches ?? [],
            status,
            compactBadge,
            validation.Issues.Count > 0);
    }

    private static HardwareSummaryCard BuildCard(
        ConfigurationCatalog catalog,
        MachineConfiguration configuration,
        BoardSpec? board,
        string slotText,
        string? slotId,
        PlacedComponent placed,
        ConfigurationValidation validation,
        Func<string, string> text)
    {
        ComponentDescriptor? card = catalog.Component(placed.ComponentId);
        string title = card is not null ? ConfigurationWorkflow.CardName(card, text, configuration, board) : placed.ComponentId;
        string details = card is not null ? MachineConfigurationEditorViewModel.FormatResources(card, placed, text) : string.Empty;

        List<HardwareSummaryAttachment> attachments = [];
        if (card is not null && placed.Attachments is { Count: > 0 })
        {
            foreach (AttachmentPointSpec point in card.Points)
            {
                if (placed.Attachments.TryGetValue(point.Id, out PlacedAttachment? found))
                {
                    AttachmentDescriptor? dev = catalog.Attachment(found.AttachmentId);
                    string devName = dev is not null ? text(dev.Caption) : found.AttachmentId;
                    attachments.Add(new HardwareSummaryAttachment(point.Label, devName));
                }
            }
        }

        bool hasConflict = MachineConfigurationEditorViewModel.HasComponentConflict(validation, slotId, placed.ComponentId);
        return new HardwareSummaryCard(slotText, title, details, attachments, hasConflict);
    }

    private static string FormatMemory(int ramKb)
    {
        if (ramKb <= 0)
        {
            return string.Empty;
        }

        return ramKb >= 1024 && ramKb % 1024 == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{ramKb / 1024} MB")
            : string.Create(CultureInfo.InvariantCulture, $"{ramKb} KB");
    }

    private static string ShortBoardName(string boardName, string boardKey)
    {
        if (boardKey.Contains("5150", StringComparison.OrdinalIgnoreCase)) return "5150";
        if (boardKey.Contains("5160", StringComparison.OrdinalIgnoreCase)) return "5160";
        if (boardKey.Contains("5170", StringComparison.OrdinalIgnoreCase)) return "5170";
        if (boardKey.Contains("386", StringComparison.OrdinalIgnoreCase)) return "386";
        if (boardKey.Contains("286", StringComparison.OrdinalIgnoreCase)) return "286";
        return boardName;
    }
}
