using WpfApp4.Modules.BbcMicro.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.BbcMicro;

internal static class BbcMicroExpansions
{
    public static readonly IReadOnlyList<ExpansionDefinition<BbcMicroViewModel>> All =
    [
        new(new("bbcmicro", "jim-ram", "JIM RAM", ExpansionBus.ExpansionPort, NameKey: "BbcMicro_JimRam"),
            vm => vm.JimAttached, (vm, attached) => vm.SetJimAttached(attached)),
        new(new("bbcmicro", "econet", "Econet", ExpansionBus.ExpansionPort),
            vm => vm.EconetAttached, (vm, attached) => vm.SetEconetAttached(attached))
    ];
}
