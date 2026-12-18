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

    [C128BlockProbeFact]
    public void BlockReadyProbeRunsOnTheEmulatedVdc()
    {
        string path = Environment.GetEnvironmentVariable("WPFAPP_C128_BLOCK_PROBE")!;
        byte[] prg = File.ReadAllBytes(path);
        Assert.Equal(0x1C01, prg[0] | (prg[1] << 8));
        using var machine = new C128Machine(ReadRoms()!);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal)));
        machine.Bus.LoadRam(0x1C01, prg.AsSpan(2));
        Assert.True(machine.Keyboard.TryEnqueueText("SYS 7424\r"u8));
        Assert.True(RunUntil(machine, () => machine.ActiveCpu.GetRegister("PC") is >= 0x1D00 and < 0x20A3));
        bool completed = RunUntil(machine, () => machine.ReadScreenText().Contains("SYS 7424", StringComparison.Ordinal)
            && machine.ReadScreenText().Split("READY.", StringSplitOptions.None).Length >= 3, 100_000_000);
        Assert.True(completed, machine.ReadScreenText());
        ReadOnlySpan<byte> counts = [1, 4, 7, 8, 9, 15, 16, 17, 23, 24, 25, 31, 32, 64, 128, 0,
            1, 4, 7, 8, 9, 15, 16, 17, 23, 24, 25, 31, 32, 64, 128, 0];
        int table = prg.AsSpan(2).IndexOf(counts);
        Assert.True(table >= 0);
        int results = 0x1C01 + table + counts.Length;
        byte ReadResult(int index) => machine.Bus.Read8502((ushort)(results + index));
        for (int i = 0; i < counts.Length; i++) Assert.InRange(ReadResult(i), (byte)0, (byte)160);
        Assert.True(ReadResult(15) > ReadResult(0));
        Assert.True(ReadResult(31) > ReadResult(15));
    }

    [C128CountProbeFact]
    public void BlockCountProbeReportsUpdatedAddresses()
    {
        byte[] prg = File.ReadAllBytes(Environment.GetEnvironmentVariable("WPFAPP_C128_COUNT_PROBE")!);
        using var machine = new C128Machine(ReadRoms()!);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal)));
        machine.Bus.LoadRam(0x1C01, prg.AsSpan(2));
        Assert.True(machine.Keyboard.TryEnqueueText("SYS 7424\r"u8));
        Assert.True(RunUntil(machine, () => machine.ActiveCpu.GetRegister("PC") is >= 0x1D00 and < 0x2000));
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("SYS 7424", StringComparison.Ordinal)
            && machine.ReadScreenText().Split("READY.", StringSplitOptions.None).Length >= 3, 100_000_000));
        ReadOnlySpan<byte> counts = [0, 1, 7, 8, 9, 15, 16, 255, 0, 1, 7, 8, 9, 15, 16, 255];
        int table = prg.AsSpan(2).IndexOf(counts);
        Assert.True(table >= 0);
        int results = 0x1C01 + table + counts.Length;
        for (int i = 0; i < counts.Length; i++)
        {
            int address = results + i * 4;
            int destination = (machine.Bus.Read8502((ushort)address) << 8) | machine.Bus.Read8502((ushort)(address + 1));
            int source = (machine.Bus.Read8502((ushort)(address + 2)) << 8) | machine.Bus.Read8502((ushort)(address + 3));
            int length = counts[i] == 0 ? 256 : counts[i];
            Assert.Equal(0x3000 + length, destination);
            Assert.Equal(0x2800 + (i >= 8 ? length : 0), source);
        }
    }

    [C128AccessProbeFact]
    public void AccessProbeReportsSequentialVramAddresses()
    {
        byte[] prg = File.ReadAllBytes(Environment.GetEnvironmentVariable("WPFAPP_C128_ACCESS_PROBE")!);
        using var machine = new C128Machine(ReadRoms()!);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal)));
        machine.Bus.LoadRam(0x1C01, prg.AsSpan(2));
        Assert.True(machine.Keyboard.TryEnqueueText("SYS 7424\r"u8));
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("SYS 7424", StringComparison.Ordinal)
            && machine.ReadScreenText().Split("READY.", StringSplitOptions.None).Length >= 3, 100_000_000), machine.ReadScreenText());
        ReadOnlySpan<byte> pattern = [0x12, 0xA5, 0x6C, 0xE3];
        int table = prg.AsSpan(2).IndexOf(pattern);
        Assert.True(table >= 0);
        int results = 0x1C01 + table + pattern.Length;
        for (int i = 0; i < 8; i++)
        {
            int record = results + i * 4;
            Assert.Equal(pattern[i % 4], machine.Bus.Read8502((ushort)record));
            int address = (machine.Bus.Read8502((ushort)(record + 2)) << 8)
                | machine.Bus.Read8502((ushort)(record + 3));
            Assert.Equal(0x2FFF + i % 4, address);
        }
    }

    [C128RomFact]
    public void NativeBasicBoots()
    {
        var machine = new C128Machine(ReadRoms()!);
        bool ready = RunUntil(machine, () => machine.ReadScreenText().Contains("BASIC V7.0", StringComparison.Ordinal)
            && machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal));
        Assert.True(ready, $"Z80={machine.Z80Active}, PC={machine.ActiveCpu.GetRegister("PC"):X4}\n{machine.ReadScreenText()}");
    }

    [C128RomFact]
    public void NativeBasicBootsOn80ColumnOutput()
    {
        var machine = new C128Machine(ReadRoms()!) { Display80 = true };
        bool ready = RunUntil(machine, () => machine.ReadScreenText().Contains("BASIC V7.0", StringComparison.Ordinal)
            && machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal));
        Assert.True(ready, $"Z80={machine.Z80Active}, PC={machine.ActiveCpu.GetRegister("PC"):X4}\n{machine.ReadScreenText()}");
        byte[] pixels = new byte[C128Vdc.Width * C128Vdc.Height];
        machine.CopyDisplay(pixels);
        Assert.True(pixels.Distinct().Count() > 1, "VDC output must contain foreground and background pixels.");
    }

    [C128RomFact]
    public void BasicGraphicCommandSwitchesToVdc()
    {
        var machine = new C128Machine(ReadRoms()!);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal)));
        Assert.True(machine.Keyboard.TryEnqueueText("GRAPHIC 5\r"u8));
        machine.Display80 = true;
        bool ready = RunUntil(machine, () => machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal));
        Assert.True(ready, $"PC={machine.ActiveCpu.GetRegister("PC"):X4}\n{machine.ReadScreenText()}");
        byte[] pixels = new byte[C128Vdc.Width * C128Vdc.Height];
        machine.CopyDisplay(pixels);
        Assert.True(pixels.Distinct().Count() > 1, "VDC output must contain foreground and background pixels.");
    }

    [C128RomFact]
    public void Go64StartsC64Basic()
    {
        var machine = new C128Machine(ReadRoms()!);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal)));
        Assert.True(machine.Keyboard.TryEnqueueText("GO64\r"u8));
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("ARE YOU SURE", StringComparison.Ordinal)));
        Assert.True(machine.Keyboard.TryEnqueueText("Y\r"u8));
        bool booted = RunUntil(machine, () => machine.Bus.C64Mode && machine.ReadScreenText().Contains("BASIC V2", StringComparison.Ordinal));
        Assert.True(booted, $"C64 mode={machine.Bus.C64Mode}, Z80={machine.Z80Active}, PC={machine.ActiveCpu.GetRegister("PC"):X4}\n{machine.ReadScreenText()}");
    }

    [C128CpmFact]
    public void CpmBootDiskStarts()
    {
        var machine = new C128Machine(ReadRoms()!);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("BASIC V7.0", StringComparison.Ordinal)
            && machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal)));
        machine.Disk.Insert(Find("c128", "cpm.d64", 174848)!, writable: false);
        Assert.True(machine.Keyboard.TryEnqueueText("BOOT\r"u8));
        bool booted = RunUntil(machine, () => machine.Z80Active && machine.FrameVersion % 50 == 0
            && machine.ReadScreenText().Contains("A>", StringComparison.Ordinal), 100_000_000);
        Assert.True(booted, $"Z80={machine.Z80Active}, PC={machine.ActiveCpu.GetRegister("PC"):X4}\n{machine.ReadScreenText()}");
        long readyFrame = machine.FrameVersion;
        Assert.True(RunUntil(machine, () => machine.FrameVersion >= readyFrame + 100, 3_000_000));
        Assert.True(machine.Keyboard.TryEnqueueText("DIR\r"u8));
        bool listed = RunUntil(machine, () => machine.FrameVersion % 50 == 0
            && machine.ReadScreenText().Contains("PIP", StringComparison.Ordinal), 50_000_000);
        Assert.True(listed, machine.ReadScreenText());
    }

    [C128PhysicalDriveFact]
    public void CpmBootsThroughPhysical1571()
    {
        byte[] driveRom = File.ReadAllBytes(Find("c128", "1571.rom", 0x8000)!);
        using var machine = new C128Machine(ReadRoms()!, driveRom);
        Assert.NotNull(machine.PhysicalDrive);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal)));
        machine.PhysicalDrive!.Insert(Find("c128", "cpm.d64", 174848)!, writable: false);
        Assert.True(machine.Keyboard.TryEnqueueText("BOOT\r"u8));
        bool booted = RunUntil(machine, () => machine.Z80Active && machine.ReadScreenText().Contains("A>", StringComparison.Ordinal), 100_000_000);
        Assert.True(booted, $"Z80={machine.Z80Active}, PC={machine.ActiveCpu.GetRegister("PC"):X4}\n{machine.ReadScreenText()}");
        Assert.True(machine.Keyboard.TryEnqueueText("DIR\r"u8));
        bool listed = RunUntil(machine, () => machine.ReadScreenText().Contains("PIP", StringComparison.Ordinal), 50_000_000);
        Assert.True(listed, machine.ReadScreenText());
    }
}

public sealed class C128BlockProbeFactAttribute : FactAttribute
{
    public C128BlockProbeFactAttribute()
    {
        if (C128RealRomTests.ReadRoms() is null || Environment.GetEnvironmentVariable("WPFAPP_C128_BLOCK_PROBE") is null)
            Skip = "Local C128/C64 ROMs and WPFAPP_C128_BLOCK_PROBE are required.";
    }
}

public sealed class C128AccessProbeFactAttribute : FactAttribute
{
    public C128AccessProbeFactAttribute()
    {
        if (C128RealRomTests.ReadRoms() is null || Environment.GetEnvironmentVariable("WPFAPP_C128_ACCESS_PROBE") is null)
            Skip = "Local C128/C64 ROMs and WPFAPP_C128_ACCESS_PROBE are required.";
    }
}

public sealed class C128CountProbeFactAttribute : FactAttribute
{
    public C128CountProbeFactAttribute()
    {
        if (C128RealRomTests.ReadRoms() is null || Environment.GetEnvironmentVariable("WPFAPP_C128_COUNT_PROBE") is null)
            Skip = "Local C128/C64 ROMs and WPFAPP_C128_COUNT_PROBE are required.";
    }
}

public sealed class C128PhysicalDriveFactAttribute : FactAttribute
{
    public C128PhysicalDriveFactAttribute()
    {
        if (C128RealRomTests.ReadRoms() is null || C128RealRomTests.Find("c128", "1571.rom", 0x8000) is null
            || C128RealRomTests.Find("c128", "cpm.d64", 174848) is null)
            Skip = "Local C128, C64 and 1571 ROMs and the CP/M disk are required.";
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
