using WpfApp4.Services;

namespace WpfApp4.Modules.CoCo;

internal static class CoCoExpansions
{
    public const string CoCoDiskId = "coco-fdc";
    public const string DragonDiskId = "dragon-dos";

    public static readonly IReadOnlyList<ExpansionDefinition<CoCoViewModel>> All =
    [
        new(new("coco", CoCoDiskId, "CoCo Disk Controller", ExpansionBus.Disk, ResetsMachine: true, NameKey: "CoCo_DiskController"),
            vm => vm.DiskControllerAttached, (vm, attached) => vm.SetDiskController(attached)),
        new(new("coco", DragonDiskId, "DragonDOS", ExpansionBus.Disk, ResetsMachine: true),
            vm => vm.DiskControllerAttached, (vm, attached) => vm.SetDiskController(attached))
    ];
}
