namespace WpfApp4.Emu.Machines.SinclairQl;

public sealed record SinclairQlProfile(string Id, string DisplayName, string RomFileName, int RamBytes)
{
    public const int CpuClockHz = 7_500_000;
    public static IReadOnlyList<SinclairQlProfile> All { get; } =
    [
        new("ql-js", "Sinclair QL · JS ROM · 128 KiB", "ql_js.rom", 128 * 1024),
        new("ql-mg", "Sinclair QL · MG ROM · 128 KiB", "ql_mg.rom", 128 * 1024),
        new("ql-js-640k", "Sinclair QL · JS ROM · 640 KiB", "ql_js.rom", 640 * 1024),
    ];

    public static SinclairQlProfile? FindById(string? id) =>
        All.FirstOrDefault(profile => string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase));
}
