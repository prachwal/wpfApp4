using WpfApp4.Emu.Machines.C128;

namespace WpfApp4.Emu.Machines.C128.Tests;

public sealed class C128RealRomTests
{
    internal static string? Find(string folder, string name, int size)
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10 && dir is not null; i++, dir = Directory.GetParent(dir)?.FullName)
        {
            string path = Path.Combine(dir, "roms", folder, name);
            if (File.Exists(path) && new FileInfo(path).Length == size) return path;
        }
        return null;
    }

    internal static C128Roms? ReadRoms()
    {
        string? basic = Find("c128", "basic.rom", 0x8000), system = Find("c128", "system.rom", 0x4000),
            charrom = Find("c128", "chargen.rom", 0x2000), c64basic = Find("c64", "c64-basic.bin", 0x2000),
            c64kernal = Find("c64", "c64-kernal.bin", 0x2000);
        return basic is null || system is null || charrom is null || c64basic is null || c64kernal is null ? null
            : new(File.ReadAllBytes(basic), File.ReadAllBytes(system), File.ReadAllBytes(charrom),
                File.ReadAllBytes(c64basic), File.ReadAllBytes(c64kernal));
    }

    private static bool RunUntil(C128Machine machine, Func<bool> condition, int maxCycles = 20_000_000)
    {
        long cycles = 0, nextCheck = 19656;
        while (cycles < maxCycles)
        {
            cycles += machine.Step().Cycles;
            if (cycles < nextCheck) continue;
            if (condition()) return true;
            nextCheck += 19656;
        }
        return false;
    }

    [C128RomFact]
    public void NativeBasicBoots()
    {
        var machine = new C128Machine(ReadRoms()!);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("BASIC 7.0", StringComparison.Ordinal)));
    }

    [C128RomFact]
    public void Go64StartsC64Basic()
    {
        var machine = new C128Machine(ReadRoms()!);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("BASIC 7.0", StringComparison.Ordinal)));
        Assert.True(machine.Keyboard.TryEnqueueText("GO64\rY\r"u8));
        Assert.True(RunUntil(machine, () => machine.Bus.C64Mode && machine.ReadScreenText().Contains("BASIC V2", StringComparison.Ordinal)));
    }

    [C128CpmFact]
    public void CpmBootDiskStarts()
    {
        var machine = new C128Machine(ReadRoms()!);
        machine.Disk.Insert(Find("c128", "cpm.d64", 174848)!, writable: false);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("BASIC 7.0", StringComparison.Ordinal)));
        Assert.True(machine.Keyboard.TryEnqueueText("BOOT\r"u8));
        Assert.True(RunUntil(machine, () => machine.Z80Active && machine.ReadScreenText().Contains("A>", StringComparison.Ordinal)));
    }
}

public sealed class C128RomFactAttribute : FactAttribute
{
    public C128RomFactAttribute()
    {
        if (C128RealRomTests.ReadRoms() is null) Skip = "Local C128 and C64 ROMs are required.";
    }
}

public sealed class C128CpmFactAttribute : FactAttribute
{
    public C128CpmFactAttribute()
    {
        if (C128RealRomTests.ReadRoms() is null || C128RealRomTests.Find("c128", "cpm.d64", 174848) is null)
            Skip = "Local C128/C64 ROMs and cpm.d64 are required.";
    }
}
