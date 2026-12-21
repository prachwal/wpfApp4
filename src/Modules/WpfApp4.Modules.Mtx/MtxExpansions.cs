using WpfApp4.Modules.Mtx.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Mtx;

internal static class MtxExpansions
{
    public const string FdxId = "fdx";
    public const string CommunicationsId = "communications";
    public static readonly IReadOnlyList<ExpansionDefinition<MtxViewModel>> All =
    [
        new(new(MtxModule.ModuleId, CommunicationsId, "Communications", ExpansionBus.ExpansionPort),
            vm => vm.CommunicationsAttached, (vm, attached) => vm.SetCommunicationsAttached(attached),
            vm => vm.FdxAttached ? "Mtx_CommunicationsRequiredByFdx" : null),
        new(new(MtxModule.ModuleId, FdxId, "FDX", ExpansionBus.Disk, ResetsMachine: true),
            vm => vm.FdxAttached, (vm, attached) => vm.SetFdxAttached(attached),
            vm => vm.FdxAvailable ? null : "Mtx_FdxRequired")
    ];
}
