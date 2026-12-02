using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Pc.Configuration;

/// <summary>
/// Urządzenia podpinane do złączy kart (z wpf-app <c>AttachmentCatalog.cs</c>). Zgodność: ten sam rodzaj co złącze karty i
/// (puste <c>Cards</c> albo id karty na liście). <c>SettingKeys</c> z wpf-app <c>PlacedSettings.EvaluateAttachment</c>; null = bez ustawień.
/// </summary>
public static class PcAttachments
{
    private static readonly string[] AtControllers = [CardIds.FdcAt, CardIds.FdcGlaDisk, CardIds.FdcHdcAt, CardIds.PlanarFdc144];

    /// <summary>Kontrolery, które przyjmują stację 3,5" 720 KB: AT-owe i wbudowane kontrolery PS/2.</summary>
    private static readonly string[] Floppy35720Controllers = [CardIds.FdcAt, CardIds.FdcHdcAt, CardIds.PlanarFdc, CardIds.PlanarFdc144];

    private static readonly string[] FloppyImageKeys = ["image", "writable"];

    public static IReadOnlyList<AttachmentDescriptor> All { get; } =
    [
        new(AttachmentIds.Floppy525360, AttachmentKinds.Floppy, "360K", "Pc_Att_Floppy525360", "Pc_Att_Floppy525360_Desc", [], FloppyImageKeys),
        new(AttachmentIds.Floppy52512, AttachmentKinds.Floppy, "1,2M", "Pc_Att_Floppy52512", "Pc_Att_Floppy52512_Desc", AtControllers, FloppyImageKeys),
        new(AttachmentIds.Floppy35720, AttachmentKinds.Floppy, "720K", "Pc_Att_Floppy35720", "Pc_Att_Floppy35720_Desc", Floppy35720Controllers, FloppyImageKeys),
        new(AttachmentIds.Floppy35144, AttachmentKinds.Floppy, "1,44M", "Pc_Att_Floppy35144", "Pc_Att_Floppy35144_Desc", AtControllers, FloppyImageKeys),
        new(AttachmentIds.HardDiskImage, AttachmentKinds.HardDisk, "HDD", "Pc_Att_HardDiskImage", "Pc_Att_HardDiskImage_Desc", [], FloppyImageKeys),
        new(AttachmentIds.HardDiskFolder, AttachmentKinds.HardDisk, "DIR", "Pc_Att_HardDiskFolder", "Pc_Att_HardDiskFolder_Desc", [], ["path"]),
        new(AttachmentIds.CdRomImage, AttachmentKinds.CdRom, "CD", "Pc_Att_CdRomImage", "Pc_Att_CdRomImage_Desc", [], ["image"]),
        new(AttachmentIds.SerialNone, AttachmentKinds.Serial, "-", "Pc_Att_NoDevice", "Pc_Att_SerialNone_Desc", []),
        new(AttachmentIds.SerialMouse, AttachmentKinds.Serial, "MOUSE", "Pc_Att_SerialMouse", "Pc_Att_SerialMouse_Desc", []),
        new(AttachmentIds.SerialHost, AttachmentKinds.Serial, "RS232", "Pc_Att_SerialHost", "Pc_Att_SerialHost_Desc", []),
        new(AttachmentIds.ParallelNone, AttachmentKinds.Parallel, "-", "Pc_Att_NoDevice", "Pc_Att_ParallelNone_Desc", []),
        new(AttachmentIds.ParallelPrinter, AttachmentKinds.Parallel, "PRN", "Pc_Att_ParallelPrinter", "Pc_Att_ParallelPrinter_Desc", [], ["output"]),
        new(AttachmentIds.ParallelCovox, AttachmentKinds.Parallel, "COV", "Pc_Att_ParallelCovox", "Pc_Att_ParallelCovox_Desc", [], ["port"]),
        new(AttachmentIds.GameJoystick, AttachmentKinds.Game, "JOY", "Pc_Att_GameJoystick", "Pc_Att_GameJoystick_Desc", []),
        new(AttachmentIds.NetNone, AttachmentKinds.Network, "-", "Pc_Att_NetNone", "Pc_Att_NetNone_Desc", [CardIds.Ne2000]),
        new(AttachmentIds.NetSlirp, AttachmentKinds.Network, "NAT", "Pc_Att_NetSlirp", "Pc_Att_NetSlirp_Desc", [CardIds.Ne2000], ["mac"]),
        new(AttachmentIds.NetHub, AttachmentKinds.Network, "HUB", "Pc_Att_NetHub", "Pc_Att_NetHub_Desc", [CardIds.Ne2000], ["hub", "mac"])
    ];
}
