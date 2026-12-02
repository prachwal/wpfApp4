using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Pc;

/// <summary>
/// The IBM PC's removable parts: the XT-IDE card (ids and names from the <c>Pc.Configuration</c> catalog) and the write
/// enable of each floppy drive. The video card is part of the profile, not an expansion.
/// </summary>
internal static class PcExpansions
{
    public const string MachineId = "pc";
    public const string DriveAWriteId = "drive-a-write";
    public const string DriveBWriteId = "drive-b-write";

    public static readonly IReadOnlyList<ExpansionDefinition<PcViewModel>> All =
    [
        new(new ExpansionInfo(MachineId, CardIds.Hdc, PcCards.Hdc.OriginalName ?? "XT-IDE", ExpansionBus.Disk, ExpansionScope.Copy, ResetsMachine: true,
                NameKey: PcCards.Hdc.Caption, McpNote: "XT-IDE hard disk controller (drive C:), resets the machine"),
            vm => vm.HasXtIde,
            (vm, attached) => vm.SetXtIde(attached)),
        new(new ExpansionInfo(MachineId, DriveAWriteId, "Drive A:", ExpansionBus.Disk, ExpansionScope.Copy, NameKey: "Pc_DriveAWritable",
                McpNote: "Floppy A: write enable; no reset"),
            vm => vm.IsFloppyWritable(0),
            (vm, writable) => vm.SetFloppyWritable(0, writable)),
        new(new ExpansionInfo(MachineId, DriveBWriteId, "Drive B:", ExpansionBus.Disk, ExpansionScope.Copy, NameKey: "Pc_DriveBWritable",
                McpNote: "Floppy B: write enable; no reset"),
            vm => vm.IsFloppyWritable(1),
            (vm, writable) => vm.SetFloppyWritable(1, writable)),
    ];
}
