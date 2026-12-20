using WpfApp4.Modules.SordM5.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.SordM5;

internal static class SordM5Expansions
{
    public const string SerialId = "si-5";

    public static readonly IReadOnlyList<ExpansionDefinition<SordM5ViewModel>> All =
    [
        new(new(SordM5Module.ModuleId, SerialId, "SI-5 RS-232", ExpansionBus.ExpansionPort,
            ResetsMachine: true, NameKey: "SordM5_SerialCard"),
            vm => vm.Si5Attached, (vm, attached) => vm.SetSi5Attached(attached))
    ];
}
