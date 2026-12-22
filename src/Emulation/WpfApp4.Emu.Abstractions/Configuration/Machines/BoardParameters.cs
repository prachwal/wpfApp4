using System.IO.Enumeration;

namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

internal static class BoardParameters
{
    public static IReadOnlyList<ParameterSpec> List(BoardSpec board)
    {
        List<ParameterSpec> result = [];
        if (board.RamKb.Count > 0)
            result.Add(Number(MachineConfiguration.RamParameter, "Configurator_Ram", ParameterKind.Ram, board.RamKb.Select(value => (long)value), board.DefaultRamKb));
        if (board.ClocksHz.Count > 0)
            result.Add(Number(MachineConfiguration.ClockParameter, "Configurator_Clock", ParameterKind.Clock, board.ClocksHz, board.DefaultClockHz));
        result.AddRange(board.Parameters ?? []);
        return result;
    }

    private static ParameterSpec Number(string key, string label, ParameterKind kind, IEnumerable<long> values, long defaultValue)
    {
        static string Format(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new(key, label, kind, [.. values.Select(value => new ParameterOption(Format(value), Format(value)))], Format(defaultValue), Group: "general");
    }

    public static bool Accepts(BoardSpec board, ParameterSpec parameter, string value)
    {
        if (parameter.Kind == ParameterKind.RomSet)
            return board.RomSetList.Any(set => set.Id == value)
                && (parameter.Options.Count == 0 || parameter.Options.Any(option => option.Value == value));
        if (parameter.Options.Any(option => option.Value == value)) return true;
        if (parameter.Files is not { } files) return false;
        var path = value.Replace('\\', '/');
        var directory = files.Directory.Replace('\\', '/').TrimEnd('/') + "/";
        if (!path.StartsWith(directory, StringComparison.OrdinalIgnoreCase)) return false;
        var name = path[directory.Length..];
        return name.Length > 0 && !name.Contains('/') && name != ".."
            && FileSystemName.MatchesSimpleExpression(files.Pattern, name, ignoreCase: true);
    }
}
