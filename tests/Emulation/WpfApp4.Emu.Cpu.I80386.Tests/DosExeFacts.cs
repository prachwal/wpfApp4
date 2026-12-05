namespace WpfApp4.Emu.Cpu.I80386.Tests;

/// <summary>Test that needs tools/pctest/&lt;exe&gt; (not in git; see tools/pctest/README.md). Skipped when the file is missing.</summary>
internal sealed class DosExeFactAttribute : FactAttribute
{
    public DosExeFactAttribute(string exe) => Skip = DosExe.MissingReason(exe);
}

internal sealed class DosExeTheoryAttribute : TheoryAttribute
{
    public DosExeTheoryAttribute(params string[] exes)
    {
        foreach (var exe in exes)
            if (DosExe.MissingReason(exe) is { } reason) { Skip = reason; return; }
    }
}

internal static class DosExe
{
    public static string? FindPath(string exe)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var objPath = Path.Combine(dir.FullName, "artifacts", "dos-obj", "pctest", exe);
            if (File.Exists(objPath)) return objPath;
            var treePath = Path.Combine(dir.FullName, "artifacts", "dos-tree", "DEMOS", "TEST", exe);
            if (File.Exists(treePath)) return treePath;
            var dosPath = Path.Combine(dir.FullName, "tools", "dos", "pctest", exe);
            if (File.Exists(dosPath)) return dosPath;
            var legacyPath = Path.Combine(dir.FullName, "tools", "pctest", exe);
            if (File.Exists(legacyPath)) return legacyPath;
        }
        return null;
    }

    public static string? MissingReason(string exe) =>
        FindPath(exe) is not null
            ? null
            : $"tools/dos/pctest/{exe} is not in the repo; build it from the .ASM source with Open Watcom (see tools/dos/pctest/README.md).";
}
