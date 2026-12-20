using WpfApp4.Modules.Oric.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Oric;

internal static class OricExpansions
{
    public static readonly IReadOnlyList<ExpansionDefinition<OricViewModel>> All =
    [
        new(new("oric", "acia-6551", "6551 serial interface", ExpansionBus.Internal, ResetsMachine: true),
            vm => vm.SerialAttached, (vm, attached) => vm.SetSerialAttached(attached)),
        new(new("oric", "jasmin", "Jasmin", ExpansionBus.Disk, ResetsMachine: true),
            vm => vm.JasminAttached, (vm, attached) => vm.SetJasminAttached(attached))
    ];
}
