using WpfApp4.Services;

namespace WpfApp4.Modules.CoCo;

internal static class CoCoExpansions
{
    public const string CoCoDiskId = "coco-fdc";
    public const string DragonDiskId = "dragon-dos";
    public const string Rs232Id = "deluxe-rs232";
    public const string MaplinId = "dragon-maplin-rs232";

    public static readonly IReadOnlyList<ExpansionDefinition<CoCoViewModel>> All =
    [
        new(new("coco", CoCoDiskId, "CoCo Disk Controller", ExpansionBus.Disk, ResetsMachine: true, NameKey: "CoCo_DiskController"),
            vm => vm.DiskControllerAttached, (vm, attached) => vm.SetDiskController(attached)),
        new(new("coco", DragonDiskId, "DragonDOS", ExpansionBus.Disk, ResetsMachine: true),
            vm => vm.DiskControllerAttached, (vm, attached) => vm.SetDiskController(attached)),
        new(new("coco", Rs232Id, "Deluxe RS-232 Program Pak", ExpansionBus.ExpansionPort, ResetsMachine: true),
            vm => vm.Rs232Attached, (vm, attached) => vm.SetRs232Pak(attached)),
        new(new("coco", MaplinId, "Maplin RS-232/Modem Interface", ExpansionBus.ExpansionPort, ResetsMachine: true),
            vm => vm.MaplinAttached, (vm, attached) => vm.SetMaplinSerial(attached))
    ];
}
