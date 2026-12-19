namespace WpfApp4.Emu.Machines.Msx.Tests;

internal static class CmdcyclesReport
{
    private static readonly Dictionary<string, byte> Commands = new(StringComparer.Ordinal)
    {
        ["Copy: LMMM-TEOR"] = 0x90, ["Copy: HMMM"] = 0xD0, ["Copy: YMMM"] = 0xE0,
        ["Fill: HMMV"] = 0xC0, ["Fill: LMMV"] = 0x80, ["Line: LINE-TEOR"] = 0x70
    };

    public static Dictionary<byte, int[,]> Parse(string text, int screen, string condition)
    {
        if (!text.Contains($"screen {screen}, mode: {condition}.", StringComparison.OrdinalIgnoreCase)
            || !text.Contains("VDP detected: V9938", StringComparison.OrdinalIgnoreCase)
            || !text.Contains("## CYCLES", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a V9938 cmdcycles cycle table with matching screen and condition.");

        var result = new Dictionary<byte, int[,]>();
        int[,]? table = null;
        int row = 0;
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            if (!trimmed.StartsWith('|')) { table = null; continue; }
            string[] cells = trimmed.Trim('|').Split('|', StringSplitOptions.TrimEntries);
            if (Commands.TryGetValue(cells[0], out byte command))
            {
                if (cells.Length != 9 || !cells.Skip(1).SequenceEqual(Enumerable.Range(1, 8).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                    || !result.TryAdd(command, table = new int[8, 8]))
                    throw new InvalidDataException("Invalid or duplicate cmdcycles table header.");
                row = 0;
            }
            else if (table is not null && int.TryParse(cells[0], out int height))
            {
                if (cells.Length != 9 || height != row + 1 || height > 8)
                    throw new InvalidDataException("Invalid cmdcycles row.");
                for (int x = 0; x < 8; x++)
                    if (!int.TryParse(cells[x + 1], out table[row, x]) || table[row, x] < 20)
                        throw new InvalidDataException("Invalid cmdcycles measurement.");
                row++;
            }
        }
        if (result.Count != Commands.Count || result.Values.Any(t => t[7, 7] == 0))
            throw new InvalidDataException("Incomplete cmdcycles report.");
        return result;
    }
}
