using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>What a printer-capable view model exposes to <see cref="PrinterExpansionViewModel.Definitions{THost}"/>.</summary>
public interface IPrinterExpansionHost
{
    PrinterStatus? PrinterStatus { get; }

    /// <summary>Attach the profile, or detach it when it is the attached one (as the view models do today).</summary>
    bool SetPrinter(string profileId, bool attached);
}

/// <summary>Builds the removable-printer entries shared by emulator view models.</summary>
public static class PrinterExpansionViewModel
{
    public const string ExpansionPrefix = "printer-";

    public static IReadOnlyList<EmulatorExpansion> CreateExpansions(
        IReadOnlyList<PrinterPanelChoice> printers,
        bool canAttach,
        string? attachedProfileId,
        string? unavailableReason = null) =>
        [.. printers.Select(printer => new EmulatorExpansion(
            ExpansionPrefix + printer.Id,
            printer.Name,
            canAttach,
            string.Equals(attachedProfileId, printer.Id, StringComparison.OrdinalIgnoreCase),
            canAttach ? null : unavailableReason))];

    public static IReadOnlyList<string> CopyExpansionIds(IReadOnlyList<PrinterPanelChoice> printers) =>
        [.. printers.Select(printer => ExpansionPrefix + printer.Id)];

    public static IReadOnlyList<ExpansionDefinition<THost>> Definitions<THost>(string machineId, ExpansionBus bus,
        IReadOnlyList<PrinterPanelChoice> printers, Func<THost, string?>? unavailableReasonKey = null)
        where THost : IPrinterExpansionHost =>
        [.. printers.Select(p => new ExpansionDefinition<THost>(
            new ExpansionInfo(machineId, ExpansionPrefix + p.Id, p.Name, bus, McpNote: $"{p.Name}, {bus}"),
            host => string.Equals(host.PrinterStatus?.ProfileId, p.Id, StringComparison.OrdinalIgnoreCase),
            (host, attached) => host.SetPrinter(p.Id, attached),
            unavailableReasonKey))];

    public static bool IsPrinterExpansion(string id) =>
        id.StartsWith(ExpansionPrefix, StringComparison.OrdinalIgnoreCase);

    public static bool SetAttached(string id, bool attached, Func<string, bool, bool> setPrinter)
    {
        ArgumentNullException.ThrowIfNull(setPrinter);
        return IsPrinterExpansion(id) && setPrinter(id[ExpansionPrefix.Length..], attached);
    }
}
