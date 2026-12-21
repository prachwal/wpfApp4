using WpfApp4.Modules.Svi.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Svi;

internal static class SviExpansions
{
    public static readonly IReadOnlyList<ExpansionDefinition<SviViewModel>> All =
    [
        new(new("svi", "svi-fdc", "SVI-801", ExpansionBus.Disk, ResetsMachine: true, NameKey: "Svi_DiskController"),
            vm => vm.DiskControllerAttached, (vm, attached) => vm.SetDiskController(attached)),
        new(new("svi", "sv-805", "SV-805 RS-232", ExpansionBus.ExpansionPort, ResetsMachine: true, NameKey: "Svi_SerialCard"),
            vm => vm.SerialCardAttached, (vm, attached) => vm.SetSerialCard(attached)),
        new(new("svi", "sv-701", "SV-701", ExpansionBus.ExpansionPort, ResetsMachine: true, NameKey: "Svi_ModemCard"),
            vm => vm.ModemAttached, (vm, attached) => vm.SetModem(attached)),
        new(new("svi", "sv-802", "SV-802 Centronics", ExpansionBus.ExpansionPort, ResetsMachine: true, NameKey: "Svi_PrinterCard"),
            vm => vm.PrinterCardAttached, (vm, attached) => vm.SetPrinterCard(attached)),
        new(new("svi", "sv-806", "SV-806", ExpansionBus.ExpansionPort, ResetsMachine: false, NameKey: "Svi_80ColumnCard"),
            vm => vm.Column80Attached, (vm, attached) => vm.SetColumn80Attached(attached))
    ];
}
