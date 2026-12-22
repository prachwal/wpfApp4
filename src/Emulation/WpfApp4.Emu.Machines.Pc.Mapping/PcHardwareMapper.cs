using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Machines.Pc.Mapping;

/// <summary>Configuration cannot be mapped (unknown board or card, validator errors, a CPU no record exists for).</summary>
public sealed class PcMappingException(string message, IReadOnlyList<string>? codes = null) : Exception(message)
{
    /// <summary>Validator error codes behind "invalid configuration" (empty for other causes).</summary>
    public IReadOnlyList<string> Codes { get; } = codes ?? [];
}

/// <summary>
/// Things a configuration asks for that <see cref="PcHardware"/> / <see cref="PcAtHardware"/> / <see cref="Pc386Hardware"/> cannot express yet. The mapper
/// reports them instead of faking them; the caller (module PC, stage B2) decides whether to refuse the machine.
/// Open items are tracked in docs/import/t17-configurator.md, section "Etap B1".
/// </summary>
public static class PcMappingGaps
{
    /// <summary>
    /// Kept for the module's gap names. Both families take their clock from the configuration (<see cref="PcMapping.ClockHz"/>): 8 MHz PS/2
    /// 25/30 and 10 MHz PS/2 286 are no gap any more, so nothing reports it.
    /// </summary>
    public const string Clock = "clock";
    /// <summary>MCGA outside an XT-class board (PS/2 25/30 map to <c>McgaAdapter</c>, T15 stage 1b); the AT record has no MCGA.</summary>
    public const string Mcga = "mcga";
    /// <summary>3.5" 720 KB drive on a controller other than the PS/2 planar one (T15). The planar FDC of PS/2 25/30 is mapped.</summary>
    public const string Fdc720 = "fdc-720k";
    public const string FdcAtCompatible = "fdc-at-compatible";
    /// <summary>Kept for the module's gap names: <see cref="PcHardware.Coprocessor"/> now carries the 8087 on XT-class boards.</summary>
    public const string Coprocessor = "coprocessor";
    /// <summary>Cassette, Covox, printer or game port on an AT board: <see cref="PcAtHardware"/> has no such field (a bare LPT1 has: <see cref="PcAtHardware.Lpt1"/>).</summary>
    public const string AtPeripherals = "at-peripherals";
    public const string Network = "network";
    public const string CdRom = "cdrom";
    public const string HardDiskFolder = "hdd-folder";
    /// <summary>A jumper (SB, COM, LPT port/IRQ/DMA) differs from the fixed value the records assume.</summary>
    public const string Jumpers = "jumpers";
    /// <summary>The <c>bios</c> parameter picks a BIOS file; the PC module reads its fixed BIOS files only.</summary>
    public const string Bios = "bios";
}

/// <summary>Result of <see cref="PcHardwareMapper.Map"/>: exactly one of <see cref="Xt"/> / <see cref="At"/> / <see cref="Pc386"/> is set.</summary>
public sealed record PcMapping(BoardSpec Board, string Cpu, long ClockHz, PcHardware? Xt, PcAtHardware? At, IReadOnlyList<string> Gaps, Pc386Hardware? Pc386 = null);

/// <summary>
/// MachineConfiguration + BoardSpec to the lean hardware records of Emu.Machines.Pc (rewritten for wpfApp4, not copied from wpf-app).
/// Pure: no files are opened except by <see cref="BiosPath"/>. COM1/LPT1 come from the serial/parallel/multi-I/O/planar card,
/// DriveB from a driveB attachment on a floppy controller, XtIde from the hdc card, Covox/printer/mouse from LPT/COM attachments.
/// </summary>
public static class PcHardwareMapper
{
    public const string CpuParameter = "cpu";
    public const string BiosParameter = ConfigurationFile.BiosParameter;

    /// <summary>XT-IDE option ROM window when the configuration has no hdc card to say otherwise (the card's jumper default).</summary>
    public const int DefaultXtIdeRomAddress = 0xCA000;

    private static readonly string[] FloppyControllers = [CardIds.Fdc, CardIds.FdcAt, CardIds.FdcGlaDisk, CardIds.FdcHdcAt, CardIds.PlanarFdc, CardIds.PlanarFdc144];
    private static readonly string[] AtControllers = [CardIds.FdcAt, CardIds.FdcGlaDisk, CardIds.FdcHdcAt, CardIds.PlanarFdc144];
    private static readonly string[] DiskCards = [CardIds.Hdc, CardIds.FdcHdcAt, CardIds.PlanarHdc, CardIds.PlanarHdcAt];
    private static readonly string[] SerialCards = [CardIds.Serial, CardIds.MultiIo, CardIds.PlanarSerial];
    private static readonly string[] ParallelCards = [CardIds.Parallel, CardIds.MultiIo, CardIds.PlanarParallel];

    /// <summary>Validates against <paramref name="catalog"/> and maps; XT family for 8088/8086, AT for 80286, <see cref="Pc386Hardware"/> for 80386.</summary>
    public static PcMapping Map(ConfigurationCatalog catalog, MachineConfiguration configuration, bool hardDiskImage = false, bool secondHardDiskImage = false)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(configuration);
        var board = catalog.Board(configuration.BoardKey)
            ?? throw new PcMappingException($"Unknown board '{configuration.BoardKey}'.");
        foreach (var item in configuration.Components)
            if (catalog.Component(item.ComponentId) is null)
                throw new PcMappingException($"Unknown card '{item.ComponentId}'.");
        var errors = new ConfigurationValidator(catalog).Validate(configuration).Issues
            .Where(issue => issue.Severity == ConfigurationIssueSeverity.Error).Select(issue => issue.Code).ToArray();
        if (errors.Length > 0)
            throw new PcMappingException($"Configuration '{configuration.Id}' is invalid: {string.Join(", ", errors)}.", errors);

        var cpu = Processor(configuration, board);
        var clock = ClockHz(configuration, board);
        var gaps = Gaps(configuration, board);
        return cpu switch
        {
            "8088" or "8086" => new(board, cpu, clock, ToXt(configuration, board), null, gaps),
            "80286" => new(board, cpu, clock, null, ToAt(configuration, board, hardDiskImage, secondHardDiskImage), gaps),
            "80386" or "80486" or "80486sx" or "80486dx" or "80486dx2" => new(board, cpu, clock, null, null, gaps, ToPc386(configuration, board, hardDiskImage, secondHardDiskImage)),
            _ => throw new PcMappingException($"No hardware record for CPU '{cpu}'."),
        };
    }

    public static string Processor(MachineConfiguration configuration, BoardSpec board) =>
        configuration.Parameter(CpuParameter, BoardProcessor(board))!;

    public static string BoardProcessor(BoardSpec board) =>
        board.ParameterList.FirstOrDefault(parameter => parameter.Key == CpuParameter)?.Default ?? CoprocessorNaming.DefaultCpu;

    public static int RamKb(MachineConfiguration configuration, BoardSpec board) => Within(configuration.NumberParameter(MachineConfiguration.RamParameter) is { } ram && ram <= int.MaxValue ? (int)ram : null, board.RamKb, board.DefaultRamKb);

    public static long ClockHz(MachineConfiguration configuration, BoardSpec board) => Within(configuration.NumberParameter(MachineConfiguration.ClockParameter), board.ClocksHz, board.DefaultClockHz);

    /// <summary>
    /// Full path of the BIOS chosen by the <c>bios</c> parameter, or null when none is chosen. The path stays inside
    /// <paramref name="romDirectory"/> (<see cref="ConfigurationFile.ResolveBios"/>) and the file must exist.
    /// </summary>
    public static string? BiosPath(string romDirectory, MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var value = configuration.Parameter(BiosParameter);
        if (string.IsNullOrWhiteSpace(value)) return null;
        var path = ConfigurationFile.ResolveBios(romDirectory, value);
        if (!File.Exists(path))
            throw new ConfigurationFileException($"BIOS '{value}' is missing from the roms directory.");
        return path;
    }

    /// <summary>XT family (5150, 5160, PS/2 25/30). The PS/2 planar FDC is AT-compatible (3F7h) with 3.5" 720 KB drives; the MCGA card maps to <c>McgaAdapter</c>.</summary>
    public static PcHardware ToXt(MachineConfiguration configuration, BoardSpec board)
    {
        var rom = configuration.Find(CardIds.Hdc) is { } hdc ? PlacedSettings.Value(PcCards.Hdc, "rom", hdc.Settings) : DefaultXtIdeRomAddress;
        var serial = MapSerialPorts(configuration);
        return new PcHardware(
            DriveB: HasDriveB(configuration),
            RamKb: RamKb(configuration, board),
            ExactTiming: ExactTiming(configuration, board),
            MdaAdapter: configuration.Has(CardIds.Mda),
            HerculesAdapter: configuration.Has(CardIds.Hercules),
            EgaAdapter: HasEga(configuration),
            XtIde: configuration.Has(CardIds.Hdc) || configuration.Has(CardIds.PlanarHdc),
            XtIdeRomAddress: rom,
            AdLib: configuration.Has(CardIds.AdLib),
            SoundBlaster: HasSoundBlaster(configuration),
            Covox: Attached(configuration, ParallelCards, AttachmentIds.ParallelCovox) is not null,
            Lpt1: HasAny(configuration, ParallelCards),
            GameJoystick: Attached(configuration, [CardIds.MultiIo], AttachmentIds.GameJoystick) is not null,
            Com1: serial.Com1,
            SerialMouse: serial.SerialMouse,
            LptPrinter: Attached(configuration, ParallelCards, AttachmentIds.ParallelPrinter) is not null,
            Cassette: configuration.Has(CardIds.Cassette),
            VgaAdapter: HasVga(configuration),
            AtCompatibleFdc: configuration.Has(CardIds.PlanarFdc),
            Floppy35720: configuration.Has(CardIds.PlanarFdc),
            Coprocessor: configuration.Has(CardIds.Coprocessor),
            McgaAdapter: configuration.Has(CardIds.Mcga),
            SoundBlasterJumpers: SoundBlasterJumpers(configuration),
            Com1Jumpers: serial.Com1Jumpers,
            Lpt1Jumpers: ParallelJumpers(configuration),
            Com2: serial.Com2,
            Com2Jumpers: serial.Com2Jumpers,
            SerialMouseOnCom2: serial.SerialMouseOnCom2,
            VirtMouse: configuration.Has(CardIds.VirtMouse),
            Timing: board.TimingOrDefault,
            Is8088: Processor(configuration, board) == "8088",
            XtSwitches: board.Key == PcBoards.Ibm5160Key,
            Ps2Planar: PcBoards.Ps2XtBoards.Contains(board.Key));
    }

    /// <summary>AT family (5170, PS/2 30 286 / 50 / 60 as far as the record goes). <paramref name="hardDiskImage"/>: the caller found the hd0 image.</summary>
    public static PcAtHardware ToAt(MachineConfiguration configuration, BoardSpec board, bool hardDiskImage = false, bool secondHardDiskImage = false)
    {
        var serial = MapSerialPorts(configuration);
        return new(
            RamBytes: RamKb(configuration, board) * 1024,
            ExactTiming: ExactTiming(configuration, board),
            EgaAdapter: HasEga(configuration),
            DriveB: HasDriveB(configuration),
            HardDiskInstalled: hardDiskImage && Attached(configuration, DiskCards, "hd0", AttachmentIds.HardDiskImage) is not null,
            Coprocessor: configuration.Has(CardIds.Coprocessor),
            DriveAType: CmosFloppyType(Attachment(configuration, AtControllers, "driveA")),
            DriveBType: Attachment(configuration, AtControllers, "driveB") is { } b ? CmosFloppyType(b) : null,
            SecondHardDisk: secondHardDiskImage && Attached(configuration, DiskCards, "hd1", AttachmentIds.HardDiskImage) is not null,
            AdLib: configuration.Has(CardIds.AdLib),
            SoundBlaster: HasSoundBlaster(configuration),
            Com1: serial.Com1,
            SerialMouse: serial.SerialMouse,
            Ps2Mouse: configuration.Has(CardIds.Ps2Mouse),
            VirtMouse: configuration.Has(CardIds.VirtMouse),
            MdaAdapter: configuration.Has(CardIds.Mda),
            HerculesAdapter: configuration.Has(CardIds.Hercules),
            VgaAdapter: HasVga(configuration),
            SystemControlPortA: PcBoards.Ps2AtBoards.Contains(board.Key, StringComparer.OrdinalIgnoreCase),
            Lpt1: HasAny(configuration, ParallelCards),
            SoundBlasterJumpers: SoundBlasterJumpers(configuration),
            Com1Jumpers: serial.Com1Jumpers,
            Lpt1Jumpers: ParallelJumpers(configuration),
            Network: Network(configuration),
            Com2: serial.Com2,
            Com2Jumpers: serial.Com2Jumpers,
            SerialMouseOnCom2: serial.SerialMouseOnCom2);
    }

    /// <summary>Generic PC 386. The NE2000 maps to the card with the net-none backend (a hub or SLIRP attachment is stored, not connected: T16 stage 5); the CD-ROM (cd0) maps to the ATAPI drive; the 387 is off unless the coprocessor tile is placed.</summary>
    public static Pc386Hardware ToPc386(MachineConfiguration configuration, BoardSpec board, bool hardDiskImage = false, bool secondHardDiskImage = false)
    {
        var serial = MapSerialPorts(configuration);
        return new(
            RamBytes: RamKb(configuration, board) * 1024,
            EgaAdapter: HasEga(configuration),
            VgaAdapter: HasVga(configuration),
            DriveB: HasDriveB(configuration),
            HardDiskInstalled: hardDiskImage && Attached(configuration, DiskCards, "hd0", AttachmentIds.HardDiskImage) is not null,
            SecondHardDisk: secondHardDiskImage && Attached(configuration, DiskCards, "hd1", AttachmentIds.HardDiskImage) is not null,
            Coprocessor: configuration.Has(CardIds.Coprocessor),
            AdLib: configuration.Has(CardIds.AdLib),
            SoundBlaster: HasSoundBlaster(configuration),
            Com1: serial.Com1,
            SerialMouse: serial.SerialMouse,
            Ps2Mouse: configuration.Has(CardIds.Ps2Mouse),
            VirtMouse: configuration.Has(CardIds.VirtMouse),
            Lpt1: HasAny(configuration, ParallelCards),
            CdRom: Attached(configuration, DiskCards, "cd0", AttachmentIds.CdRomImage) is not null,
            Network: Network(configuration),
            SoundBlasterJumpers: SoundBlasterJumpers(configuration),
            Com1Jumpers: serial.Com1Jumpers,
            Lpt1Jumpers: ParallelJumpers(configuration),
            DriveAType: CmosFloppyType(Attachment(configuration, AtControllers, "driveA")),
            DriveBType: Attachment(configuration, AtControllers, "driveB") is { } b ? CmosFloppyType(b) : (byte)4,
            Com2: serial.Com2,
            Com2Jumpers: serial.Com2Jumpers,
            SerialMouseOnCom2: serial.SerialMouseOnCom2);
    }

    /// <summary>Port, IRQ and DMA of the Sound Blaster from its jumpers, or null without the card.</summary>
    private static bool HasSoundBlaster(MachineConfiguration configuration) =>
        configuration.Has(CardIds.SoundBlaster) || configuration.Has(CardIds.SoundBlaster16);

    public static SoundBlasterConfig? SoundBlasterJumpers(MachineConfiguration configuration) =>
        configuration.Find(CardIds.SoundBlaster16) is { } sb16
            ? new SoundBlasterConfig(PlacedSettings.Value(PcCards.SoundBlaster16, "port", sb16.Settings),
                PlacedSettings.Value(PcCards.SoundBlaster16, "irq", sb16.Settings),
                PlacedSettings.Value(PcCards.SoundBlaster16, "dma", sb16.Settings), SoundBlasterModel.Sb16,
                PlacedSettings.Value(PcCards.SoundBlaster16, "dma16", sb16.Settings))
            : configuration.Find(CardIds.SoundBlaster) is { } card
            ? new SoundBlasterConfig(PlacedSettings.Value(PcCards.SoundBlaster, "port", card.Settings), PlacedSettings.Value(PcCards.SoundBlaster, "irq", card.Settings),
                PlacedSettings.Value(PcCards.SoundBlaster, "dma", card.Settings))
            : null;

    /// <summary>Base I/O port and IRQ of the serial card (<c>Serial</c> or <c>MultiIo</c>) from its jumpers, or null without one.</summary>
    public static PcPortConfig? SerialJumpers(MachineConfiguration configuration) =>
        MapSerialPorts(configuration).Com1Jumpers;

    private static (bool Com1, PcPortConfig? Com1Jumpers, bool Com2, PcPortConfig? Com2Jumpers, bool SerialMouse, bool SerialMouseOnCom2) MapSerialPorts(MachineConfiguration configuration)
    {
        List<(PcPortConfig Port, bool HasMouse)> cards = [];
        foreach (var item in configuration.Components)
        {
            if (string.Equals(item.ComponentId, CardIds.Serial, StringComparison.OrdinalIgnoreCase))
            {
                if (PortFromJumper(PcCards.Serial, "port", item.Settings) is { } port)
                    cards.Add((port, HasAttachment(item, "port", AttachmentIds.SerialMouse)));
            }
            else if (string.Equals(item.ComponentId, CardIds.MultiIo, StringComparison.OrdinalIgnoreCase))
            {
                if (PortFromJumper(PcCards.MultiIo, "com.port", item.Settings) is { } port)
                    cards.Add((port, HasAttachment(item, "com", AttachmentIds.SerialMouse)));
            }
            else if (string.Equals(item.ComponentId, CardIds.PlanarSerial, StringComparison.OrdinalIgnoreCase))
            {
                cards.Add((new PcPortConfig(0x3F8, 4), HasAttachment(item, "port", AttachmentIds.SerialMouse)));
            }
        }

        if (cards.Count == 0)
            return (false, null, false, null, false, false);
        if (cards.Count == 1)
            return (true, cards[0].Port, false, null, cards[0].HasMouse, false);

        cards.Sort(static (a, b) => ComOrder(a.Port.BasePort).CompareTo(ComOrder(b.Port.BasePort)));
        var c0 = cards[0];
        var c1 = cards[1];
        return (true, c0.Port, true, c1.Port, c0.HasMouse || c1.HasMouse, !c0.HasMouse && c1.HasMouse);

        static int ComOrder(int basePort) => basePort switch
        {
            0x3F8 => 0,
            0x2F8 => 1,
            0x3E8 => 2,
            0x2E8 => 3,
            _ => 4,
        };

        static bool HasAttachment(PlacedComponent item, string point, string attachmentId) =>
            item.Attachments is not null && item.Attachments.TryGetValue(point, out var a) && a.AttachmentId == attachmentId;

        static PcPortConfig? PortFromJumper(ComponentDescriptor card, string key, IReadOnlyDictionary<string, string>? settings)
        {
            var jumper = card.JumperList.FirstOrDefault(j => j.Key == key);
            if (jumper is null) return null;
            var chosen = PlacedSettings.Chosen(jumper, settings);
            return chosen.Resources?.Io is { Count: > 0 } io && chosen.Resources.Irq is { } irq
                ? new PcPortConfig(io[0].Start, irq)
                : null;
        }
    }

    /// <summary>Base I/O port and IRQ of the parallel card (<c>Parallel</c> or <c>MultiIo</c>) from its jumpers, or null without one.</summary>
    public static PcPortConfig? ParallelJumpers(MachineConfiguration configuration) =>
        PortJumper(configuration, (CardIds.Parallel, PcCards.Parallel, "port"), (CardIds.MultiIo, PcCards.MultiIo, "lpt.port"));

    private static PcPortConfig? PortJumper(MachineConfiguration configuration, params (string Id, ComponentDescriptor Card, string Key)[] candidates)
    {
        foreach (var (id, card, key) in candidates)
        {
            if (configuration.Find(id) is not { } placed) continue;
            var jumper = card.JumperList.FirstOrDefault(j => j.Key == key);
            if (jumper is null) continue;
            var chosen = PlacedSettings.Chosen(jumper, placed.Settings);
            if (chosen.Resources?.Io is { Count: > 0 } io && chosen.Resources.Irq is { } irq)
                return new PcPortConfig(io[0].Start, irq);
        }
        return null;
    }

    /// <summary>
    /// The NE2000 of the configuration (port and IRQ from its jumpers, MAC and hub name from the <c>lan</c> attachment), or null without the card. The backend kind is
    /// the attached one (<c>net-none</c>, <c>net-hub</c>, <c>net-slirp</c>); the hub and the SLIRP stay a cable to nowhere until the user ticks the consent box in the
    /// panel (<c>ConsentGatedBackend</c>), so nothing connects from here.
    /// </summary>
    public static Ne2000Config? Network(MachineConfiguration configuration)
    {
        var card = configuration.Components.FirstOrDefault(item => string.Equals(item.ComponentId, CardIds.Ne2000, StringComparison.OrdinalIgnoreCase));
        if (card is null) return null;
        PlacedAttachment? lan = card.Attachments is not null && card.Attachments.TryGetValue("lan", out var found) ? found : null;
        var kind = lan is null ? NetworkBackendFactory.NetNone : NetworkBackendFactory.Normalize(lan.AttachmentId) ?? NetworkBackendFactory.NetNone;
        return new Ne2000Config(PlacedSettings.Value(PcCards.Ne2000, "port", card.Settings), PlacedSettings.Value(PcCards.Ne2000, "irq", card.Settings),
            kind, lan is null ? null : Setting(lan, "mac"), lan is null ? null : Setting(lan, "hub"));
    }

    /// <summary>The attachment id chosen on the NE2000's <c>lan</c> point (<c>net-none</c>, <c>net-hub</c>, <c>net-slirp</c>); null without the card; <c>net-none</c> when nothing is attached.</summary>
    public static string? RequestedNetworkBackend(MachineConfiguration configuration) =>
        configuration.Components.FirstOrDefault(item => string.Equals(item.ComponentId, CardIds.Ne2000, StringComparison.OrdinalIgnoreCase)) is { } card
            ? card.Attachments is not null && card.Attachments.TryGetValue("lan", out var lan) ? lan.AttachmentId : AttachmentIds.NetNone
            : null;

    /// <summary>The configuration has a CD-ROM drive (a <c>cdrom-image</c> on <c>cd0</c>).</summary>
    public static bool HasCdRom(MachineConfiguration configuration) => Attached(configuration, DiskCards, "cd0", AttachmentIds.CdRomImage) is not null;

    /// <summary>Image of the hd0 hard disk (<c>image</c> setting of a hdd-image), or null.</summary>
    public static string? HardDiskImage(MachineConfiguration configuration) =>
        Attachment(configuration, DiskCards, "hd0") is { AttachmentId: AttachmentIds.HardDiskImage } a ? Setting(a, "image") : null;

    /// <summary>A hdd-folder attachment: the drive (<c>hd0</c> = C:, <c>hd1</c> = D:) and its <c>path</c> setting (relative to the image directory; null when missing).</summary>
    public readonly record struct HostFolderRequest(string Point, string? Path);

    /// <summary>The hdd-folder attachments of the disk cards. The path is not checked here: <c>HostFolderPolicy.Resolve</c> does that when the folder is shared.</summary>
    public static IReadOnlyList<HostFolderRequest> HardDiskFolders(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        List<HostFolderRequest> folders = [];
        foreach (var item in configuration.Components)
        {
            if (!DiskCards.Contains(item.ComponentId, StringComparer.OrdinalIgnoreCase) || item.Attachments is null) continue;
            foreach (var (point, attached) in item.Attachments)
                if (attached.AttachmentId == AttachmentIds.HardDiskFolder) folders.Add(new(point, Setting(attached, "path")));
        }
        return folders;
    }

    /// <summary>Image in drive A: (<c>image</c> setting), or null.</summary>
    public static string? FloppyAImage(MachineConfiguration configuration) =>
        Attachment(configuration, FloppyControllers, "driveA") is { } a ? Setting(a, "image") : null;

    /// <summary>An image the configuration names for a drive: <c>Point</c> is hd0, driveA, driveB or cd0; <c>Path</c> as stored (relative to the image directory, not checked here); <c>Writable</c> from the <c>writable</c> setting (a CD never is).</summary>
    public readonly record struct ConfiguredImage(string Point, string Path, bool Writable);

    /// <summary>The images the configuration puts in the drives (hd0 <c>hdd-image</c>, driveA, driveB, cd0 <c>cdrom-image</c>); the session mounts them, the paths are checked there.</summary>
    public static IReadOnlyList<ConfiguredImage> ConfiguredImages(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        List<ConfiguredImage> images = [];
        static bool On(PlacedAttachment? a) => a is not null && string.Equals(Setting(a, "writable"), "true", StringComparison.OrdinalIgnoreCase);
        if (HardDiskImage(configuration) is { } disk) images.Add(new("hd0", disk, On(Attachment(configuration, DiskCards, "hd0"))));
        if (FloppyAImage(configuration) is { } a) images.Add(new("driveA", a, On(Attachment(configuration, FloppyControllers, "driveA"))));
        if (Attachment(configuration, FloppyControllers, "driveB") is { } b && Setting(b, "image") is { } bImage) images.Add(new("driveB", bImage, On(b)));
        if (Attached(configuration, DiskCards, "cd0", AttachmentIds.CdRomImage) is { } cd && Setting(cd, "image") is { } cdImage) images.Add(new("cd0", cdImage, false));
        return images;
    }

    /// <summary>Gaps (see <see cref="PcMappingGaps"/>) for a configuration; empty when the records express everything.</summary>
    public static IReadOnlyList<string> Gaps(MachineConfiguration configuration, BoardSpec board)
    {
        var at = Processor(configuration, board) is "80286" or "80386" or "80486" or "80486sx" or "80486dx" or "80486dx2"; // AT-class: same controllers and peripheral limits
        var gaps = new List<string>();
        void Add(bool condition, string gap) { if (condition && !gaps.Contains(gap)) gaps.Add(gap); }

        Add(at && configuration.Has(CardIds.Mcga), PcMappingGaps.Mcga);
        // The planar FDC of an XT-class PS/2 maps its 720 KB drive; any other 720 KB drive is still not expressible.
        Add(configuration.Components.Any(item => Attachments(item).Any(a => a.AttachmentId == AttachmentIds.Floppy35720)
            && (at || !string.Equals(item.ComponentId, CardIds.PlanarFdc, StringComparison.OrdinalIgnoreCase))), PcMappingGaps.Fdc720);
        Add(configuration.Has(CardIds.Ne2000) && !at, PcMappingGaps.Network); // AT (286) and 386 boards map the NE2000
        Add(Attached(configuration, DiskCards, "cd0", AttachmentIds.CdRomImage) is not null && Processor(configuration, board) is not ("80386" or "80486" or "80486sx" or "80486dx" or "80486dx2"), PcMappingGaps.CdRom); // only the 386/486 board has the ATAPI drive
        // hdd-folder is mapped (the session shares the folder after the user's consent); a gap remains for what it cannot place:
        // no path, or drive D: on the XT-IDE card, which has one drive.
        Add(HardDiskFolders(configuration).Any(folder => folder.Path is null || (!at && folder.Point != "hd0")), PcMappingGaps.HardDiskFolder);
        Add(!JumpersAreDefault(configuration, at), PcMappingGaps.Jumpers);
        var bios = configuration.Parameter(BiosParameter);
        Add(!string.IsNullOrWhiteSpace(bios) && !(board.Key == PcBoards.Ibm5170Key && bios == PcBoards.Atlas286Bios), PcMappingGaps.Bios);
        if (at)
            Add(configuration.Has(CardIds.Cassette) || Attached(configuration, ParallelCards, AttachmentIds.ParallelCovox) is not null
                || Attached(configuration, ParallelCards, AttachmentIds.ParallelPrinter) is not null || Attached(configuration, [CardIds.MultiIo], AttachmentIds.GameJoystick) is not null,
                PcMappingGaps.AtPeripherals);
        else
        {
            Add(configuration.Components.Any(item => AtControllers.Contains(item.ComponentId, StringComparer.OrdinalIgnoreCase)), PcMappingGaps.FdcAtCompatible);
        }
        return gaps;
    }

    private static bool ExactTiming(MachineConfiguration configuration, BoardSpec board) =>
        board.OnboardList.Contains(CardIds.ExactTiming) ? configuration.Has(CardIds.ExactTiming) : board.TimingOrDefault.ExactPrefetch;

    private static bool HasVga(MachineConfiguration configuration) => configuration.Has(CardIds.Vga) || configuration.Has(CardIds.PlanarVga);

    /// <summary>The records need EGA set for VGA too ("VGA instead of EGA").</summary>
    private static bool HasEga(MachineConfiguration configuration) => configuration.Has(CardIds.Ega) || HasVga(configuration);

    private static bool HasDriveB(MachineConfiguration configuration) => Attachment(configuration, FloppyControllers, "driveB") is not null;

    private static bool HasAny(MachineConfiguration configuration, string[] cards) => cards.Any(configuration.Has);

    /// <summary>CMOS 10h drive type: 1 = 360 KB, 2 = 1.2 MB, 3 = 720 KB, 4 = 1.44 MB.</summary>
    private static byte CmosFloppyType(PlacedAttachment? attached) => attached?.AttachmentId switch
    {
        AttachmentIds.Floppy525360 => 1,
        AttachmentIds.Floppy35720 => 3,
        AttachmentIds.Floppy35144 => 4,
        _ => 2,
    };

    private static bool JumpersAreDefault(MachineConfiguration configuration, bool ne2000Mapped)
    {
        foreach (var item in configuration.Components)
        {
            if (item.Settings is null || item.Settings.Count == 0) continue;
            var card = PcCards.All.FirstOrDefault(c => string.Equals(c.Id, item.ComponentId, StringComparison.OrdinalIgnoreCase));
            if (card is null) continue;
            // Hdc "rom", SoundBlaster, Serial, Parallel, MultiIo (com.port/lpt.port) and NE2000 (AT/386) jumpers are all mapped to hardware;
            // only FdcHdcAt "hdc-irq" (single option) or NE2000 on XT remain unmapped.
            foreach (var jumper in card.JumperList)
            {
                bool mapped = (card.Id == CardIds.Hdc && jumper.Key == "rom")
                    || (ne2000Mapped && card.Id == CardIds.Ne2000)
                    || card.Id is CardIds.SoundBlaster or CardIds.SoundBlaster16
                    || (card.Id == CardIds.Serial && jumper.Key == "port")
                    || (card.Id == CardIds.Parallel && jumper.Key == "port")
                    || (card.Id == CardIds.MultiIo && jumper.Key is "com.port" or "lpt.port");
                if (!mapped && PlacedSettings.Chosen(jumper, item.Settings).Value != jumper.Default)
                    return false;
            }
        }
        return true;
    }

    private static IEnumerable<PlacedAttachment> Attachments(PlacedComponent item) => item.Attachments?.Values ?? [];

    private static PlacedAttachment? Attachment(MachineConfiguration configuration, string[] cards, string point)
    {
        foreach (var item in configuration.Components)
            if (cards.Contains(item.ComponentId, StringComparer.OrdinalIgnoreCase) && item.Attachments is not null
                && item.Attachments.TryGetValue(point, out var attached))
                return attached;
        return null;
    }

    /// <summary>Any attachment with the given id on the given cards (any point), or on <paramref name="point"/> when given.</summary>
    private static PlacedAttachment? Attached(MachineConfiguration configuration, string[] cards, string point, string attachmentId) =>
        Attachment(configuration, cards, point) is { } a && a.AttachmentId == attachmentId ? a : null;

    private static PlacedAttachment? Attached(MachineConfiguration configuration, string[] cards, string attachmentId) =>
        configuration.Components.Where(item => cards.Contains(item.ComponentId, StringComparer.OrdinalIgnoreCase))
            .SelectMany(Attachments).FirstOrDefault(a => a.AttachmentId == attachmentId);

    private static string? Setting(PlacedAttachment attached, string key) =>
        attached.Settings is not null && attached.Settings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static int Within(int? value, IReadOnlyList<int> allowed, int fallback) =>
        value is { } chosen && (allowed.Count == 0 || allowed.Contains(chosen)) ? chosen : fallback;

    private static long Within(long? value, IReadOnlyList<long> allowed, long fallback) =>
        value is { } chosen && (allowed.Count == 0 || allowed.Contains(chosen)) ? chosen : fallback;
}
