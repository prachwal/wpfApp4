using WpfApp4.Modules.CreatiVision.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.CreatiVision;

internal static class CreatiVisionExpansions
{
    public static readonly IReadOnlyList<ExpansionDefinition<CreatiVisionViewModel>> All =
    [
        new(new("creativision", "io-interface", "Serial & Parallel I/O", ExpansionBus.ExpansionPort,
                ResetsMachine: false, NameKey: "CreatiVision_IoCard"),
            vm => vm.IoAttached, (vm, attached) => vm.SetIoAttached(attached))
    ];
}
