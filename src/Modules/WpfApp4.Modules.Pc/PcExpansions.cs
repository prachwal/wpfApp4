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
    public const string Com1Id = "com1";
    public const string SerialMouseId = "serial-mouse";
    public const string LptPrinterId = "lpt1-printer";
    public const string CassetteId = "cassette";

    /// <summary>The XT-only parts: the AT board has none of them (its own WD1003 and EGA are part of the profile).</summary>
    private static string? NotOnAt(PcViewModel vm) => vm.IsAt ? "Pc_Expansion_NotOnAt" : null;

    public static readonly IReadOnlyList<ExpansionDefinition<PcViewModel>> All =
    [
        new(new ExpansionInfo(MachineId, CardIds.Hdc, PcCards.Hdc.OriginalName ?? "XT-IDE", ExpansionBus.Isa, ExpansionScope.Configuration, ResetsMachine: true,
                NameKey: PcCards.Hdc.Caption, McpNote: "XT-IDE hard disk controller (drive C:), resets the machine; not on the AT (its WD1003 is built in)"),
            vm => vm.HasXtIde,
            (vm, attached) => vm.SetXtIde(attached),
            vm => vm.IsAt ? "Pc_Expansion_HdcBuiltIn" : vm.UnavailableKey(CardIds.Hdc, !vm.HasXtIde)),
        new(new ExpansionInfo(MachineId, DriveAWriteId, "Drive A:", ExpansionBus.Disk, ExpansionScope.Copy, NameKey: "Pc_DriveAWritable",
                McpNote: "Floppy A: write enable; no reset"),
            vm => vm.IsFloppyWritable(0),
            (vm, writable) => vm.SetFloppyWritable(0, writable)),
        new(new ExpansionInfo(MachineId, DriveBWriteId, "Drive B:", ExpansionBus.Disk, ExpansionScope.Copy, NameKey: "Pc_DriveBWritable",
                McpNote: "Floppy B: write enable; no reset"),
            vm => vm.IsFloppyWritable(1),
            (vm, writable) => vm.SetFloppyWritable(1, writable)),
        new(new ExpansionInfo(MachineId, CardIds.AdLib, "AdLib OPL2", ExpansionBus.Isa, ExpansionScope.Configuration, ResetsMachine: true,
                NameKey: PcCards.AdLib.Caption, McpNote: "AdLib OPL2 music card at 388h, resets the machine; refused while sb is attached"),
            vm => vm.HasAdLib,
            (vm, attached) => vm.SetAdLib(attached),
            vm => vm.HasSoundBlaster ? "Pc_AdLibSbConflict" : vm.UnavailableKey(CardIds.AdLib, !vm.HasAdLib)),
        new(new ExpansionInfo(MachineId, CardIds.SoundBlaster, "Sound Blaster 2.0", ExpansionBus.Isa, ExpansionScope.Configuration, ResetsMachine: true,
                NameKey: PcCards.SoundBlaster.Caption, McpNote: "Sound Blaster 2.0 at 220h, IRQ 7, DMA 1 (includes AdLib), resets the machine"),
            vm => vm.HasSoundBlaster,
            (vm, attached) => vm.SetSoundBlaster(attached),
            vm => vm.HasAdLib ? "Pc_SbAdLibConflict" : vm.UnavailableKey(CardIds.SoundBlaster, !vm.HasSoundBlaster)),
        new(new ExpansionInfo(MachineId, AttachmentIds.ParallelCovox, "Covox Speech Thing", ExpansionBus.Centronics, ExpansionScope.Configuration, ResetsMachine: true,
                NameKey: "Pc_Att_ParallelCovox", McpNote: "Covox Speech Thing on LPT1 (378h), resets the machine; excludes lpt1-printer"),
            vm => vm.HasCovox,
            (vm, attached) => vm.SetCovox(attached),
            vm => NotOnAt(vm) ?? (vm.HasLptPrinter ? "Pc_LptCovoxConflict" : vm.UnavailableKey(AttachmentIds.ParallelCovox, !vm.HasCovox))),
        new(new ExpansionInfo(MachineId, AttachmentIds.GameJoystick, "Game port", ExpansionBus.JoystickPort, ExpansionScope.Configuration, ResetsMachine: true,
                NameKey: "Pc_Att_GameJoystick", McpNote: "IBM game port at 201h for a joystick (port 1), resets the machine; not on the AT"),
            vm => vm.HasGameJoystick,
            (vm, attached) => vm.SetGameJoystick(attached),
            vm => NotOnAt(vm) ?? vm.UnavailableKey(AttachmentIds.GameJoystick, !vm.HasGameJoystick)),
        new(new ExpansionInfo(MachineId, Com1Id, "COM1", ExpansionBus.Isa, ExpansionScope.Configuration, ResetsMachine: true,
                NameKey: PcCards.Serial.Caption, McpNote: "COM1 serial card (3F8h, IRQ 4); its cable is served by serial_attach (serial.devices); resets the machine; not on the AT yet"),
            vm => vm.HasCom1,
            (vm, attached) => vm.SetCom1(attached),
            vm => NotOnAt(vm) ?? vm.UnavailableKey(Com1Id, !vm.HasCom1)),
        new(new ExpansionInfo(MachineId, SerialMouseId, "Microsoft serial mouse", ExpansionBus.Internal, ExpansionScope.Configuration, ResetsMachine: true,
                NameKey: "Pc_Att_SerialMouse", McpNote: "Microsoft serial mouse on COM1 (1200 7N1); replaces the COM1 cable; needs com1; drive it with set_mouse; resets the machine; not on the AT"),
            vm => vm.HasSerialMouse,
            (vm, attached) => vm.SetSerialMouse(attached),
            vm => NotOnAt(vm) ?? (vm.HasCom1 ? vm.UnavailableKey(SerialMouseId, !vm.HasSerialMouse) : "Pc_Com1Required")),
        new(new ExpansionInfo(MachineId, LptPrinterId, "LPT1 printer", ExpansionBus.Centronics, ExpansionScope.Configuration, ResetsMachine: true,
                NameKey: "Pc_Att_ParallelPrinter", McpNote: "Epson FX-80 printer on LPT1 (378h, IRQ 7), output in printer_save/printer_clear; excludes parallel-covox; resets the machine; not on the AT"),
            vm => vm.HasLptPrinter,
            (vm, attached) => vm.SetLptPrinter(attached),
            vm => NotOnAt(vm) ?? (vm.HasCovox ? "Pc_LptCovoxConflict" : vm.UnavailableKey(LptPrinterId, !vm.HasLptPrinter))),
        new(new ExpansionInfo(MachineId, CassetteId, "Cassette deck", ExpansionBus.Internal, ExpansionScope.Configuration, ResetsMachine: true,
                NameKey: PcCards.Cassette.Caption, McpNote: "cassette deck on the DIN socket (port 61h/62h); tapes with emulator_media tape_load; resets the machine; not on the AT"),
            vm => vm.HasCassette,
            (vm, attached) => vm.SetCassette(attached),
            vm => NotOnAt(vm) ?? vm.UnavailableKey(CassetteId, !vm.HasCassette)),
    ];
}
