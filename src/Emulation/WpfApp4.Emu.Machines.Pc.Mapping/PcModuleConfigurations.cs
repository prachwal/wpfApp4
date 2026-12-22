using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Mapping;

/// <summary>
/// What the PC module offers: one catalog for the XT, AT, PS/2 and Generic 386 boards and the thirteen
/// "basic" presets the module lists as profiles (select_profile). A basic preset is a board with a video card and floppy
/// drives only, so it builds a machine the records express completely; hard disk, sound, COM and LPT are the module's
/// expansions on top of it. The ids are new on purpose (T17 owner decision 2): there are no aliases for the old ids.
/// </summary>
public static class PcModuleConfigurations
{
    public const string DefaultId = "pc5150-cga";

    private static readonly string[] ExtraCards = [CardIds.MultiIo, CardIds.Cassette, CardIds.ExactTiming, CardIds.Coprocessor, CardIds.VirtMouse, CardIds.Hdc];

    private static readonly (string Video, string Name)[] XtVideos =
        [(CardIds.Cga, "CGA"), (CardIds.Mda, "MDA"), (CardIds.Hercules, "Hercules"), (CardIds.Ega, "EGA"), (CardIds.Vga, "VGA")];

    /// <summary>The profiles: 5150 and 5160 with each of five video cards, 5170 with EGA or VGA, and the Generic PC 386 with VGA (the Bochs BIOS needs the VGA option ROM).</summary>
    public static IReadOnlyList<MachineConfiguration> Basic { get; } = BuildBasic();

    /// <summary>Boards of the XT, AT, PS/2 and Generic 386 families; every card and device; the basic presets and the built-in ones of these boards.</summary>
    public static ConfigurationCatalog Catalog { get; } = BuildCatalog();

    public static MachineConfiguration? FindBasic(string id) =>
        Basic.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    private static ConfigurationCatalog BuildCatalog()
    {
        IReadOnlyList<BoardSpec> boards = [.. PcCatalogs.Xt.Boards, .. PcCatalogs.At.Boards, .. PcCatalogs.Ps2.Boards, .. PcCatalogs.Pc386.Boards];
        return new("pc", boards, PcCards.All, PcAttachments.All, [.. Basic, .. PcPresets.For(boards)]);
    }

    private static List<MachineConfiguration> BuildBasic()
    {
        var list = new List<MachineConfiguration>();
        foreach (var (source, id, name) in new[] { ("ibm-pc-5150", "pc5150", "IBM PC 5150"), ("ibm-pc-5160", "pc5160", "IBM PC/XT 5160") })
            foreach (var (video, videoName) in XtVideos)
                list.Add(Strip(Source(source), $"{id}-{video}", $"{name} · {videoName}", video));
        var at = Source("ibm-pc-5170");
        foreach (var (video, videoName) in XtVideos.Where(item => item.Video is CardIds.Ega or CardIds.Vga))
        {
            var config = Strip(at, $"pc5170-{video}", $"IBM PC/AT 5170 · {videoName}", video);
            // The AT board: floppy A 1.2 MB, B 1.44 MB, no disk image (the module mounts one when the user chooses it).
            list.Add(config with
            {
                Components = [.. config.Components.Select(item => item.ComponentId != CardIds.FdcHdcAt ? item : item with
                {
                    Attachments = new Dictionary<string, PlacedAttachment>
                    {
                        ["driveA"] = item.Attachments!["driveA"],
                        ["driveB"] = new(AttachmentIds.Floppy35144),
                    },
                })],
            });
        }

        // Generic PC 386: floppy A 1.2 MB, B 1.44 MB, VGA and the CD-ROM (ATAPI, cd0) and the shared host folder (hd1, seen only after the user's consent);
        // NE2000, sound and the 387 are not in a basic profile (the NE2000 maps with net-none; the 387 is fitted in the configurator).
        var generic386 = Source("generic-pc-386");
        list.Add(generic386 with
        {
            Id = "pc386-vga",
            Name = "Generic PC 386 · VGA",
            BuiltIn = true,
            Components = [.. generic386.Components
                .Where(item => item.ComponentId is CardIds.FdcHdcAt or CardIds.Vga)
                .Select(item => item.ComponentId != CardIds.FdcHdcAt ? item : item with
                {
                    Attachments = new Dictionary<string, PlacedAttachment>
                    {
                        ["driveA"] = item.Attachments!["driveA"],
                        ["driveB"] = item.Attachments["driveB"],
                        ["hd1"] = item.Attachments["hd1"],
                        ["cd0"] = item.Attachments["cd0"],
                    },
                })],
        });
        var generic486 = Source("generic-pc-486");
        var generic486Components = generic486.Components
            .Where(item => item.ComponentId is CardIds.FdcHdcAt or CardIds.Vga)
            .Select(item => item.ComponentId != CardIds.FdcHdcAt ? item : item with
            {
                Attachments = new Dictionary<string, PlacedAttachment>
                {
                    ["driveA"] = item.Attachments!["driveA"],
                    ["driveB"] = item.Attachments["driveB"],
                    ["hd1"] = item.Attachments["hd1"],
                    ["cd0"] = item.Attachments["cd0"],
                },
            })
            .ToArray();
        foreach (var (id, name, cpu, clockHz) in new[]
        {
            ("pc486sx-vga", "Generic PC 486SX · VGA", "80486sx", 25_000_000L),
            ("pc486dx-vga", "Generic PC 486DX · VGA", "80486dx", 33_000_000L),
            ("pc486dx2-vga", "Generic PC 486DX2 · VGA", "80486dx2", 66_000_000L),
        })
        {
            list.Add((generic486 with
            {
                Id = id,
                Name = name,
                BuiltIn = true,
                Parameters = new Dictionary<string, string>(generic486.Parameters ?? new Dictionary<string, string>())
                {
                    [PcHardwareMapper.CpuParameter] = cpu,
                },
                Components = [.. generic486Components],
            }).WithNumberParameter(MachineConfiguration.ClockParameter, clockHz));
        }
        return list;
    }

    private static MachineConfiguration Source(string id) => PcPresets.All.Single(item => item.Id == id);

    /// <summary>The preset without extra cards, retaining the board's default timing, with the video card swapped.</summary>
    private static MachineConfiguration Strip(MachineConfiguration source, string id, string name, string video)
    {
        var board = PcCatalogs.All.SelectMany(catalog => catalog.Boards).Single(board => board.Key == source.BoardKey);
        var exact = board.OnboardList.Contains(CardIds.ExactTiming) && board.TimingOrDefault.ExactPrefetch;
        return source with
        {
            Id = id,
            Name = name,
            BuiltIn = true,
            Components = [.. source.Components
                .Where(item => !ExtraCards.Contains(item.ComponentId) || exact && item.ComponentId == CardIds.ExactTiming)
                .Select(item => item.ComponentId is CardIds.Cga or CardIds.Ega ? item with { ComponentId = video } : item)],
        };
    }
}

/// <summary>
/// Whether the PC module can start a configuration: the validator must pass and the mapper must report no gap (a gap is
/// something the hardware records cannot express, so building the machine would drop it silently). Pure; no files are read.
/// </summary>
public sealed record PcStartCheck(PcMapping? Mapping, IReadOnlyList<string> InvalidCodes, string? InvalidReason, IReadOnlyList<string> Gaps)
{
    public bool CanStart => Mapping is not null && InvalidReason is null && Gaps.Count == 0;

    /// <summary>The module's catalog is used; the hard disk image is not part of the check (the module mounts images itself).</summary>
    public static PcStartCheck Run(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        try
        {
            var mapping = PcHardwareMapper.Map(PcModuleConfigurations.Catalog, configuration);
            return new(mapping, [], null, mapping.Gaps);
        }
        catch (PcMappingException exception)
        {
            return new(null, exception.Codes, exception.Message, []);
        }
    }
}
