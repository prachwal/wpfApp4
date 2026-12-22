namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

/// <summary>Reports ROM availability using the same profile lookup and checks as the machine session.</summary>
public sealed class ProfileRomSetCatalog(ConfigurationCatalog catalog, Func<string, IReadOnlyList<string>> missingRoms) : IRomSetCatalog
{
    public IReadOnlyList<RomSetStatus> Status(string boardKey) => catalog.Board(boardKey)?.RomSetList
        .Select(set => Check(boardKey, set.Id)).OfType<RomSetStatus>().ToArray() ?? [];

    public RomSetStatus? Check(string boardKey, string romSetId)
    {
        var set = catalog.Board(boardKey)?.RomSetList.FirstOrDefault(item => item.Id == romSetId);
        var profile = catalog.Presets.FirstOrDefault(item => item.BoardKey == boardKey && item.Parameter("romSet") == romSetId);
        if (set is null || profile is null) return null;
        var missing = missingRoms(profile.Id);
        var roles = set.Files.Where(file => file.Paths.Any(path =>
            missing.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))).Select(file => file.Role).ToArray();
        return new(set, missing.Count == 0, roles);
    }
}
