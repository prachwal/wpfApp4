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
        new(new ExpansionInfo(MachineId, CardIds.AdLib, "AdLib OPL2", ExpansionBus.Internal, ExpansionScope.Copy, ResetsMachine: true,
                NameKey: PcCards.AdLib.Caption, McpNote: "AdLib OPL2 music card at 388h, resets the machine; refused while sb is attached"),
            vm => vm.HasAdLib,
            (vm, attached) => vm.SetAdLib(attached),
            vm => vm.HasSoundBlaster ? "Pc_AdLibSbConflict" : null),
        new(new ExpansionInfo(MachineId, CardIds.SoundBlaster, "Sound Blaster 2.0", ExpansionBus.Internal, ExpansionScope.Copy, ResetsMachine: true,
                NameKey: PcCards.SoundBlaster.Caption, McpNote: "Sound Blaster 2.0 at 220h, IRQ 7, DMA 1 (includes AdLib), resets the machine"),
            vm => vm.HasSoundBlaster,
            (vm, attached) => vm.SetSoundBlaster(attached),
            vm => vm.HasAdLib ? "Pc_SbAdLibConflict" : null),
        new(new ExpansionInfo(MachineId, AttachmentIds.ParallelCovox, "Covox Speech Thing", ExpansionBus.Centronics, ExpansionScope.Copy, ResetsMachine: true,
                NameKey: "Pc_Att_ParallelCovox", McpNote: "Covox Speech Thing on LPT1 (378h), resets the machine"),
            vm => vm.HasCovox,
            (vm, attached) => vm.SetCovox(attached)),
        new(new ExpansionInfo(MachineId, AttachmentIds.GameJoystick, "Game port", ExpansionBus.JoystickPort, ExpansionScope.Copy, ResetsMachine: true,
                NameKey: "Pc_Att_GameJoystick", McpNote: "IBM game port at 201h for a joystick (port 1), resets the machine"),
            vm => vm.HasGameJoystick,
            (vm, attached) => vm.SetGameJoystick(attached)),
    ];
}
