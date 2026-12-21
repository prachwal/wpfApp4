using WpfApp4.Modules.SordM5.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.SordM5;

internal static class SordM5Expansions
{
    public const string SerialId = "si-5";
    public const string SerialExmId = "si-5-exm";
    public const string ParallelId = "pi-5";
    public const string DiskId = "fd-5";

    public static readonly IReadOnlyList<ExpansionDefinition<SordM5ViewModel>> All =
    [
        new(new(SordM5Module.ModuleId, SerialId, "SI-5 RS-232", ExpansionBus.ExpansionPort,
            ResetsMachine: true, NameKey: "SordM5_SerialCard"),
            vm => vm.Si5Attached, (vm, attached) => vm.SetSi5Attached(attached)),
        new(new(SordM5Module.ModuleId, SerialExmId, "SI-5 ROM select: EXM", ExpansionBus.ExpansionPort,
            ResetsMachine: true, NameKey: "SordM5_Si5ExternalMemory"),
            vm => vm.Si5ExternalMemorySelect, (vm, attached) => vm.SetSi5ExternalMemorySelect(attached),
            vm => vm.Si5Attached ? null : "SordM5_Si5Required"),
        new(new(SordM5Module.ModuleId, ParallelId, "PI-5", ExpansionBus.ExpansionPort, ResetsMachine: true),
            vm => vm.Pi5Attached, (vm, attached) => vm.SetPi5Attached(attached),
            vm => vm.Fd5Attached ? "SordM5_Pi5Required" : null),
        new(new(SordM5Module.ModuleId, DiskId, "FD-5", ExpansionBus.Disk, ResetsMachine: true),
            vm => vm.Fd5Attached, (vm, attached) => vm.SetFd5Attached(attached),
            vm => vm.Fd5Available ? null : "SordM5_Fd5RomRequired")
    ];
}
