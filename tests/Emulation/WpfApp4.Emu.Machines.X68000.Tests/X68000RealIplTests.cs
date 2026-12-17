using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class LocalX68000IplFactAttribute : FactAttribute
{
    public LocalX68000IplFactAttribute()
    {
        if (LocalX68000Roms.FindDirectory() is null)
            Skip = "Local ROMs required: roms/x68000/iplrom.dat and cgrom.dat";
    }
}

internal static class LocalX68000Roms
{
    public static string? FindDirectory()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "x68000");
            if (File.Exists(Path.Combine(candidate, "iplrom.dat")) && File.Exists(Path.Combine(candidate, "cgrom.dat")))
                return candidate;
        }
        return null;
    }
}

public sealed class X68000RealIplTests
{
    [LocalX68000IplFact]
    public void IplReachesTextOutputWithoutDiskWithinBoundedCycles()
    {
        string directory = LocalX68000Roms.FindDirectory()!;
        X68000Machine machine = X68000Machine.Create(X68000Profile.All[0],
            File.ReadAllBytes(Path.Combine(directory, "iplrom.dat")),
            File.ReadAllBytes(Path.Combine(directory, "cgrom.dat")));

        machine.Machine.Run(60_000_000, CancellationToken.None);

        // With no disk inserted, the reference IPL writes its boot error to TVRAM.
        Assert.True(machine.Bus.Tvram.Count(value => value != 0) > 64);
    }
}
