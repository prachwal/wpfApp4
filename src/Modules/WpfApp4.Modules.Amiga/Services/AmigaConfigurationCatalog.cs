using System.Globalization;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Modules.Amiga.Services;

/// <summary>Strongly-typed hardware/media/port settings resolved from a <see cref="MachineConfiguration"/>.</summary>
public sealed record AmigaResolvedSettings(
    AmigaProfile Profile,
    AmigaMemoryConfiguration Memory,
    int ExternalFloppyDrives,
    AmigaParallelDevice ParallelDevice,
    AmigaVideoOutputMode VideoOutputMode,
    string? DefaultHdfPath,
    string? PrinterProfileId = null);

/// <summary>Catalog describing all Amiga board presets and their configurable parameters.</summary>
public static class AmigaConfigurationCatalog
{
    public const string MachineId = "amiga";
    public const string DefaultWorkbenchHdfPath = "images/amiga/hdd/workbench-40mb.hdf";

    public const string RomSetParam = "romSet";
    public const string CpuParam = "cpu";
    public const string ChipsetParam = "chipset";
    public const string RtcParam = "rtc";
    public const string ChipRamParam = "chipRam";
    public const string TrapdoorParam = "trapdoor";
    public const string FastRamParam = "fastRam";
    public const string PcmciaParam = "pcmcia";
    public const string ExternalFloppiesParam = "externalFloppies";
    public const string IdeParam = "ide";
    public const string DefaultHdfParam = "defaultHdf";
    public const string VideoOutputParam = "videoOutput";
    public const string ParallelDeviceParam = "parallelDevice";

    private const string SystemRomSetId = "system";

    private static readonly IReadOnlyList<ParameterOption> CpuOptions =
    [
        new("68000", "68000"),
        new("68ec020", "68EC020"),
        new("68ec030", "68EC030"),
        new("68030", "68030")
    ];

    private static string CpuParamValue(M68kCpuModel model) => model switch
    {
        M68kCpuModel.Mc68030 => "68030",
        M68kCpuModel.Mc68ec030 => "68ec030",
        M68kCpuModel.Mc68ec020 => "68ec020",
        _ => "68000"
    };

    private static readonly IReadOnlyList<ParameterOption> ChipsetOptions =
    [
        new("ocs", "OCS"),
        new("ecs", "ECS"),
        new("aga", "AGA")
    ];

    private static readonly IReadOnlyList<ParameterOption> OnOffOptions =
    [
        new("off", "Off"),
        new("on", "On")
    ];

    private static readonly IReadOnlyList<ParameterOption> ChipRamOptions =
    [
        new("512", "512 KiB"),
        new("1024", "1 MiB"),
        new("2048", "2 MiB")
    ];

    private static readonly IReadOnlyList<ParameterOption> FastRamOptions =
    [
        new("none", "None"),
        new("2m", "2 MiB"),
        new("4m", "4 MiB"),
        new("8m", "8 MiB")
    ];

    private static readonly IReadOnlyList<ParameterOption> PcmciaOptions =
    [
        new("none", "None"),
        new("1m", "1 MiB"),
        new("2m", "2 MiB"),
        new("4m", "4 MiB")
    ];

    private static readonly IReadOnlyList<ParameterOption> ExternalFloppyOptions =
    [
        new("0", "0"),
        new("1", "1"),
        new("2", "2"),
        new("3", "3")
    ];

    private static readonly IReadOnlyList<ParameterOption> DefaultHdfOptions =
    [
        new("none", "None"),
        new(DefaultWorkbenchHdfPath, "Workbench 40 MB")
    ];

    private static readonly IReadOnlyList<ParameterOption> VideoOutputOptions =
    [
        new("rgb", "RGB"),
        new("composite", "Composite")
    ];

    private static readonly IReadOnlyList<ParameterOption> ParallelDeviceOptions =
    [
        new("none", "None"),
        new("fourPlayer", "4-Player Adapter"),
        new("fx80", "Epson FX-80"),
        new("fx100", "Epson FX-100")
    ];

    public static ConfigurationCatalog Catalog { get; } = BuildCatalog();

    private static ConfigurationCatalog BuildCatalog()
    {
        List<BoardSpec> boards = [];
        List<MachineConfiguration> presets = [];

        foreach (AmigaProfile profile in AmigaProfile.All)
        {
            BoardSpec board = BuildBoard(profile);
            boards.Add(board);

            AmigaTrapdoorModule defaultTrapdoor = DefaultTrapdoorFor(profile);
            presets.Add(BuildConfiguration(
                profile,
                new AmigaMemoryConfiguration(defaultTrapdoor, AmigaZorroFastRamSize.None, AmigaPcmciaCard.None),
                externalFloppies: 0,
                AmigaParallelDevice.None,
                AmigaVideoOutputMode.Rgb,
                profile.DefaultHdfPath,
                id: profile.Id,
                name: profile.DisplayNameKey,
                builtIn: true));
        }

        return new ConfigurationCatalog(MachineId, boards, [], [], presets);
    }

    private static BoardSpec BuildBoard(AmigaProfile profile)
    {
        IReadOnlyList<RomFileSpec> romFiles = SystemRomFilesFor(profile);
        IReadOnlyList<RomSetSpec> romSets =
        [
            new(SystemRomSetId, "Configurator_SystemRom", null, romFiles)
        ];

        string defaultCpu = CpuParamValue(profile.CpuModel);
        string defaultChipset = profile.Chipset switch
        {
            AmigaChipset.Aga => "aga",
            AmigaChipset.Ecs => "ecs",
            _ => "ocs"
        };
        string defaultRtc = profile.HasRtc || profile.SlowRamBytes > 0 ? "on" : "off";
        string defaultChipRam = (profile.ChipRamSize / 1024).ToString(CultureInfo.InvariantCulture);
        string defaultTrapdoor = FormatTrapdoor(DefaultTrapdoorFor(profile));
        string defaultIde = profile.HasIde ? "on" : "off";
        string defaultHdf = string.Equals(profile.DefaultHdfPath, DefaultWorkbenchHdfPath, StringComparison.OrdinalIgnoreCase)
            ? DefaultWorkbenchHdfPath
            : "none";

        List<ParameterSpec> parameters =
        [
            // general
            new(RomSetParam, "Configurator_SystemRom", ParameterKind.RomSet, [], SystemRomSetId, Group: "general"),
            new(CpuParam, "Amiga_Param_Cpu", ParameterKind.Model, CpuOptions, defaultCpu, Group: "general"),
            new(ChipsetParam, "Amiga_Param_Chipset", ParameterKind.Choice, ChipsetOptions, defaultChipset, Group: "general"),
            new(RtcParam, "Amiga_Param_Rtc", ParameterKind.Choice, OnOffOptions, defaultRtc, Group: "general"),

            // memory
            new(ChipRamParam, "Amiga_Param_ChipRam", ParameterKind.Ram, ChipRamOptions, defaultChipRam, Group: "memory"),
            new(TrapdoorParam, "Amiga_TrapdoorLabel", ParameterKind.Choice, BuildTrapdoorOptions(profile), defaultTrapdoor, Group: "memory"),
        ];

        if (!profile.HasPcmcia)
            parameters.Add(new(FastRamParam, "Amiga_FastRamLabel", ParameterKind.Choice, FastRamOptions, "none", Group: "memory"));
        else
            parameters.Add(new(PcmciaParam, "Amiga_PcmciaLabel", ParameterKind.Choice, PcmciaOptions, "none", Group: "memory"));

        parameters.AddRange(
        [
            // storage
            new(ExternalFloppiesParam, "Amiga_ExternalFloppyLabel", ParameterKind.Choice, ExternalFloppyOptions, "0", Group: "storage"),
            new(IdeParam, "Amiga_Param_Ide", ParameterKind.Choice, OnOffOptions, defaultIde, Group: "storage"),
            new(DefaultHdfParam, "Amiga_Param_DefaultHdf", ParameterKind.Choice, DefaultHdfOptions, defaultHdf, Group: "storage"),

            // video
            new(VideoOutputParam, "Amiga_VideoOutputLabel", ParameterKind.Choice, VideoOutputOptions, "rgb", Group: "video"),

            // ports
            new(ParallelDeviceParam, "Amiga_ParallelPortLabel", ParameterKind.Choice, ParallelDeviceOptions, "none", Group: "ports"),
        ]);

        return new BoardSpec(profile.Id, profile.DisplayNameKey, [], [], 0, [], 0, parameters, romSets, Family: MachineId);
    }

    public static MachineConfiguration BuildConfiguration(
        AmigaProfile profile,
        AmigaMemoryConfiguration memory,
        int externalFloppies,
        AmigaParallelDevice parallelDevice,
        AmigaVideoOutputMode videoOutputMode,
        string? defaultHdfPath,
        string? id = null,
        string? name = null,
        bool builtIn = false,
        string? printerProfileId = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(memory);

        int maxExternal = Math.Max(0, 4 - profile.BuiltInFloppyDrives);
        int clampedFloppies = Math.Clamp(externalFloppies, 0, maxExternal);

        AmigaTrapdoorModule trapdoor = profile.IsTrapdoorModuleAllowed(memory.Trapdoor)
            ? memory.Trapdoor
            : AmigaTrapdoorModule.None;
        AmigaZorroFastRamSize fastRam = trapdoor is AmigaTrapdoorModule.Fast4MWithRtc or AmigaTrapdoorModule.Fast8MWithRtc
            ? AmigaZorroFastRamSize.None
            : memory.SideFastRam;
        AmigaPcmciaCard pcmcia = profile.IsPcmciaCardAllowed(memory.PcmciaCard)
            ? memory.PcmciaCard
            : AmigaPcmciaCard.None;

        Dictionary<string, string> parameters = new(StringComparer.Ordinal)
        {
            [RomSetParam] = SystemRomSetId,
            [CpuParam] = CpuParamValue(profile.CpuModel),
            [ChipsetParam] = profile.Chipset switch
            {
                AmigaChipset.Aga => "aga",
                AmigaChipset.Ecs => "ecs",
                _ => "ocs"
            },
            [RtcParam] = profile.HasRtc || profile.SlowRamBytes > 0 ? "on" : "off",
            [ChipRamParam] = (profile.ChipRamSize / 1024).ToString(CultureInfo.InvariantCulture),
            [TrapdoorParam] = FormatTrapdoor(trapdoor),
            [ExternalFloppiesParam] = clampedFloppies.ToString(CultureInfo.InvariantCulture),
            [IdeParam] = profile.HasIde ? "on" : "off",
            [DefaultHdfParam] = string.Equals(defaultHdfPath, DefaultWorkbenchHdfPath, StringComparison.OrdinalIgnoreCase)
                ? DefaultWorkbenchHdfPath
                : "none",
            [VideoOutputParam] = FormatVideoOutput(videoOutputMode),
            [ParallelDeviceParam] = FormatParallelDevice(parallelDevice, printerProfileId),
        };

        if (!profile.HasPcmcia)
            parameters[FastRamParam] = FormatFastRam(fastRam);
        else
            parameters[PcmciaParam] = FormatPcmcia(pcmcia);

        return new MachineConfiguration(
            id ?? profile.Id,
            name ?? profile.DisplayNameKey,
            profile.Id,
            [],
            BuiltIn: builtIn,
            Parameters: parameters);
    }

    public static AmigaResolvedSettings ToAmigaSettings(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        AmigaProfile profile = AmigaProfile.All.FirstOrDefault(p =>
            string.Equals(p.Id, configuration.BoardKey, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown Amiga board key: {configuration.BoardKey}", nameof(configuration));

        AmigaTrapdoorModule trapdoor = ParseTrapdoor(configuration.Parameter(TrapdoorParam));
        if (!profile.IsTrapdoorModuleAllowed(trapdoor))
            trapdoor = AmigaTrapdoorModule.None;

        AmigaZorroFastRamSize fastRam = profile.HasPcmcia
            ? AmigaZorroFastRamSize.None
            : ParseFastRam(configuration.Parameter(FastRamParam));
        if (trapdoor is AmigaTrapdoorModule.Fast4MWithRtc or AmigaTrapdoorModule.Fast8MWithRtc)
            fastRam = AmigaZorroFastRamSize.None;

        AmigaPcmciaCard pcmcia = profile.HasPcmcia
            ? ParsePcmcia(configuration.Parameter(PcmciaParam))
            : AmigaPcmciaCard.None;
        if (!profile.IsPcmciaCardAllowed(pcmcia))
            pcmcia = AmigaPcmciaCard.None;

        int maxExternal = Math.Max(0, 4 - profile.BuiltInFloppyDrives);
        int externalFloppies = int.TryParse(configuration.Parameter(ExternalFloppiesParam), NumberStyles.None, CultureInfo.InvariantCulture, out int parsedFloppies)
            ? Math.Clamp(parsedFloppies, 0, maxExternal)
            : 0;

        (AmigaParallelDevice parallelDevice, string? printerProfileId) = ParseParallelDevice(configuration.Parameter(ParallelDeviceParam));
        AmigaVideoOutputMode videoOutputMode = ParseVideoOutput(configuration.Parameter(VideoOutputParam));

        string? rawHdf = configuration.Parameter(DefaultHdfParam);
        string? defaultHdfPath = !string.IsNullOrWhiteSpace(rawHdf) && !string.Equals(rawHdf, "none", StringComparison.OrdinalIgnoreCase)
            ? rawHdf
            : null;

        return new AmigaResolvedSettings(
            profile,
            new AmigaMemoryConfiguration(trapdoor, fastRam, pcmcia),
            externalFloppies,
            parallelDevice,
            videoOutputMode,
            defaultHdfPath,
            printerProfileId);
    }

    private static IReadOnlyList<RomFileSpec> SystemRomFilesFor(AmigaProfile profile) =>
        profile.Chipset == AmigaChipset.Aga
            ? [new("kickstart", ["amiga/kick31.rom", "amiga/kick40068.A1200", "amiga/amiga-os-310-a1200.rom", "amiga/open-firmware/EmuTOS-1.4/contents/emutos-amiga-rom-1.4/emutos-amiga.rom"])]
            : [new("kickstart", ["amiga/kick13.rom", "amiga/kick204.rom"])];

    private static AmigaTrapdoorModule DefaultTrapdoorFor(AmigaProfile profile) =>
        profile.SlowRamBytes > 0 && profile.IsTrapdoorModuleAllowed(AmigaTrapdoorModule.Slow512KWithRtc)
            ? AmigaTrapdoorModule.Slow512KWithRtc
            : AmigaTrapdoorModule.None;

    private static IReadOnlyList<ParameterOption> BuildTrapdoorOptions(AmigaProfile profile) =>
    [
        .. Enum.GetValues<AmigaTrapdoorModule>()
            .Where(profile.IsTrapdoorModuleAllowed)
            .Select(module => new ParameterOption(FormatTrapdoor(module), TrapdoorDisplayName(module)))
    ];

    private static string TrapdoorDisplayName(AmigaTrapdoorModule module) => module switch
    {
        AmigaTrapdoorModule.None => "None",
        AmigaTrapdoorModule.Slow512K => "512 KiB Slow RAM",
        AmigaTrapdoorModule.Slow512KWithRtc => "512 KiB Slow RAM + RTC",
        AmigaTrapdoorModule.Slow1M => "1 MiB Slow RAM",
        AmigaTrapdoorModule.Chip1M => "1 MiB Chip RAM",
        AmigaTrapdoorModule.RtcOnly => "RTC only",
        AmigaTrapdoorModule.Fast4MWithRtc => "4 MiB Fast RAM + RTC",
        AmigaTrapdoorModule.Fast8MWithRtc => "8 MiB Fast RAM + RTC",
        _ => module.ToString()
    };

    private static string FormatTrapdoor(AmigaTrapdoorModule value) => value switch
    {
        AmigaTrapdoorModule.Slow512K => "slow512k",
        AmigaTrapdoorModule.Slow512KWithRtc => "slow512kRtc",
        AmigaTrapdoorModule.Slow1M => "slow1m",
        AmigaTrapdoorModule.Chip1M => "chip1m",
        AmigaTrapdoorModule.RtcOnly => "rtcOnly",
        AmigaTrapdoorModule.Fast4MWithRtc => "fast4mRtc",
        AmigaTrapdoorModule.Fast8MWithRtc => "fast8mRtc",
        _ => "none"
    };

    private static AmigaTrapdoorModule ParseTrapdoor(string? value) => value?.ToLowerInvariant() switch
    {
        "slow512k" => AmigaTrapdoorModule.Slow512K,
        "slow512krtc" => AmigaTrapdoorModule.Slow512KWithRtc,
        "slow1m" => AmigaTrapdoorModule.Slow1M,
        "chip1m" => AmigaTrapdoorModule.Chip1M,
        "rtconly" => AmigaTrapdoorModule.RtcOnly,
        "fast4mrtc" => AmigaTrapdoorModule.Fast4MWithRtc,
        "fast8mrtc" => AmigaTrapdoorModule.Fast8MWithRtc,
        _ => AmigaTrapdoorModule.None
    };

    private static string FormatFastRam(AmigaZorroFastRamSize value) => value switch
    {
        AmigaZorroFastRamSize.Fast2M => "2m",
        AmigaZorroFastRamSize.Fast4M => "4m",
        AmigaZorroFastRamSize.Fast8M => "8m",
        _ => "none"
    };

    private static AmigaZorroFastRamSize ParseFastRam(string? value) => value?.ToLowerInvariant() switch
    {
        "2m" => AmigaZorroFastRamSize.Fast2M,
        "4m" => AmigaZorroFastRamSize.Fast4M,
        "8m" => AmigaZorroFastRamSize.Fast8M,
        _ => AmigaZorroFastRamSize.None
    };

    private static string FormatPcmcia(AmigaPcmciaCard value) => value switch
    {
        AmigaPcmciaCard.Sram1M => "1m",
        AmigaPcmciaCard.Sram2M => "2m",
        AmigaPcmciaCard.Sram4M => "4m",
        _ => "none"
    };

    private static AmigaPcmciaCard ParsePcmcia(string? value) => value?.ToLowerInvariant() switch
    {
        "1m" => AmigaPcmciaCard.Sram1M,
        "2m" => AmigaPcmciaCard.Sram2M,
        "4m" => AmigaPcmciaCard.Sram4M,
        _ => AmigaPcmciaCard.None
    };

    private static string FormatParallelDevice(AmigaParallelDevice value, string? printerProfileId) => value switch
    {
        AmigaParallelDevice.FourPlayerAdapter => "fourPlayer",
        AmigaParallelDevice.Printer => string.Equals(printerProfileId, "fx100", StringComparison.OrdinalIgnoreCase) ? "fx100" : "fx80",
        _ => "none"
    };

    private static (AmigaParallelDevice Device, string? PrinterProfileId) ParseParallelDevice(string? value) => value?.ToLowerInvariant() switch
    {
        "fourplayer" => (AmigaParallelDevice.FourPlayerAdapter, null),
        "fx100" => (AmigaParallelDevice.Printer, "fx100"),
        "fx80" or "printer" => (AmigaParallelDevice.Printer, "fx80"),
        _ => (AmigaParallelDevice.None, null)
    };

    private static string FormatVideoOutput(AmigaVideoOutputMode value) => value switch
    {
        AmigaVideoOutputMode.Composite => "composite",
        _ => "rgb"
    };

    private static AmigaVideoOutputMode ParseVideoOutput(string? value) => value?.ToLowerInvariant() switch
    {
        "composite" => AmigaVideoOutputMode.Composite,
        _ => AmigaVideoOutputMode.Rgb
    };
}
