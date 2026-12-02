using WpfApp4.Services;

namespace WpfApp4.ViewModels;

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

    public static bool IsPrinterExpansion(string id) =>
        id.StartsWith(ExpansionPrefix, StringComparison.OrdinalIgnoreCase);

    public static bool SetAttached(string id, bool attached, Func<string, bool, bool> setPrinter)
    {
        ArgumentNullException.ThrowIfNull(setPrinter);
        return IsPrinterExpansion(id) && setPrinter(id[ExpansionPrefix.Length..], attached);
    }
}
