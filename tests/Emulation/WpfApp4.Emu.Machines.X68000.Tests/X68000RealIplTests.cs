using WpfApp4.Emu.Machines.X68000;
using WpfApp4.Emu.Devices.Fdc;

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

public sealed class LocalX68000HumanFactAttribute : FactAttribute
{
    public LocalX68000HumanFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WPFAPP_X68000_SYSTEM_DIR") is null)
            Skip = "Set WPFAPP_X68000_SYSTEM_DIR to a directory with IPL, CGROM and Human68k disk.";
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

    [LocalX68000HumanFact]
    public void Human68kSystemDiskLoadsAndExecutesFromRam()
    {
        string? directory = Environment.GetEnvironmentVariable("WPFAPP_X68000_SYSTEM_DIR");
        X68000Machine machine = X68000Machine.Create(X68000Profile.All[0],
            File.ReadAllBytes(Path.Combine(directory!, "iplrom.dat")),
            File.ReadAllBytes(Path.Combine(directory!, "cgrom.dat")));
        SystemDisk disk = new(File.ReadAllBytes(Path.Combine(directory!, "human302.xdf")));
        machine.Bus.Storage.InsertDisk(0, disk);
        machine.Machine.Run(200_000_000, CancellationToken.None);
        string ram = System.Text.Encoding.ASCII.GetString(machine.Bus.Ram);
        Assert.True(disk.Reads > 100, $"Only {disk.Reads} sectors read.");
        Assert.Contains("Human68k", ram, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("COMMAND.X", ram, StringComparison.OrdinalIgnoreCase);
        Assert.InRange(machine.Machine.Cpu.ProgramCounter, 1u, (uint)machine.Bus.Ram.Length - 1);
    }

    [LocalX68000HumanFact]
    public void Human68kAcceptsKeyboardInputAfterBoot()
    {
        string directory = Environment.GetEnvironmentVariable("WPFAPP_X68000_SYSTEM_DIR")!;
        X68000Machine machine = X68000Machine.Create(X68000Profile.All[0],
            File.ReadAllBytes(Path.Combine(directory, "iplrom.dat")),
            File.ReadAllBytes(Path.Combine(directory, "cgrom.dat")));
        machine.Bus.Storage.InsertDisk(0, new SystemDisk(File.ReadAllBytes(Path.Combine(directory, "human302.xdf"))));
        machine.Machine.Run(600_000_000, CancellationToken.None);
        byte[] before = machine.Bus.Tvram.ToArray();
        Assert.True(machine.Bus.TypeText("ver\r"));
        machine.Machine.Run(100_000_000, CancellationToken.None);
        X68000BusSnapshot state = machine.Bus.Capture();
        Assert.Equal(state.KeyboardBytes!.Length, state.KeyboardIndex);
        Assert.False(before.AsSpan().SequenceEqual(machine.Bus.Tvram));
    }

    private sealed class SystemDisk(byte[] data) : IDiskImage
    {
        public int Tracks => 77;
        public int Sides => 2;
        public int SectorsPerTrack => 8;
        public int SectorSize => 1024;
        public bool IsWritable => false;
        public int Reads { get; private set; }
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector)
        {
            Reads++;
            return data.AsMemory(((track * Sides + side) * SectorsPerTrack + sector - 1) * SectorSize, SectorSize);
        }
        public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> contents) =>
            throw new InvalidOperationException("System disk is read-only.");
    }
}
