namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

/// <summary>Sprawdza dostępność ról ROM w lokalnym katalogu. Ścieżki są względne wobec romDirectory.</summary>
public sealed class RomSetCatalog(IBoardCatalog boards, string romDirectory) : IRomSetCatalog
{
    public IReadOnlyList<RomSetStatus> Status(string boardKey) =>
        boards.Find(boardKey)?.RomSetList.Select(CheckFiles).ToArray() ?? [];

    public RomSetStatus? Check(string boardKey, string romSetId) =>
        boards.Find(boardKey)?.RomSetList.FirstOrDefault(set => set.Id == romSetId) is { } spec ? CheckFiles(spec) : null;

    private RomSetStatus CheckFiles(RomSetSpec spec)
    {
        var missing = spec.Files.Where(file => !file.Paths.Any(Exists)).Select(file => file.Role).ToArray();
        return new(spec, missing.Length == 0, missing);
    }

    private bool Exists(string path)
    {
        try { return File.Exists(ConfigurationFile.ResolveBios(romDirectory, path)); }
        catch (ConfigurationFileException) { return false; }
    }
}
