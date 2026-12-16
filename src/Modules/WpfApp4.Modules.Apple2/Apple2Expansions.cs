using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Apple2;

internal static class Apple2Expansions
{
    public const string LanguageCardId = "language-card";
    public const string PrinterId = "printer-fx80";
    public const string SuperSerialId = "super-serial";
    public const string SilentypeId = "silentype";
    public const string MachineId = "apple2";

    public static readonly IReadOnlyList<ExpansionDefinition<Apple2ViewModel>> All =
    [
        new(new ExpansionInfo(MachineId, LanguageCardId, "16 KiB Language Card (RAM)", ExpansionBus.ExpansionPort,
                ExpansionScope.Copy, ResetsMachine: true, NameKey: "Apple2_LanguageCard", McpNote: "16 KiB RAM card in Apple II slot 0; no Autostart ROM"),
            vm => vm.Session.HasLanguageCard,
            (vm, attached) => vm.Session.SetLanguageCard(attached)),
        new(new ExpansionInfo(MachineId, PrinterId, "Epson FX-80", ExpansionBus.Centronics,
                ExpansionScope.Copy, McpNote: "Apple II Parallel Printer card in slot 1; direct byte output works, PR#1 firmware requires local 341-0019 PROM."),
            vm => vm.Session.PrinterStatus?.ProfileId == "fx80",
            (vm, attached) => ((IPrinterExpansionHost)vm).SetPrinter("fx80", attached)),
        new(new ExpansionInfo(MachineId, SuperSerialId, "Apple Super Serial Card (slot 2)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "6551 serial card in slot 2; 341-0065 ROM is optional and user-supplied."),
            vm => vm.Session.HasSuperSerialCard,
            (vm, attached) => vm.Session.SetSuperSerialCard(attached)),
        new(new ExpansionInfo(MachineId, SilentypeId, "Apple Silentype (slot 1)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "Separate Silentype interface card in slot 1; requires local 2 KiB 341-0039 ROM. The printer mechanism and byte output are not emulated."),
            vm => vm.Session.HasSilentypeCard,
            (vm, attached) => vm.Session.SetSilentypeCard(attached),
            vm => vm.Session.SilentypeUnavailableReasonKey),
    ];
}
