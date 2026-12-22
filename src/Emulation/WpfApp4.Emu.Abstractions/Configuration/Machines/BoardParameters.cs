using System.IO.Enumeration;

namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

internal static class BoardParameters
{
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
