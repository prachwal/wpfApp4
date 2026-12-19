using WpfApp4.Emu.Machines.C128;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.C128.Tests;

public sealed class C128RealRomTests(ITestOutputHelper output)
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

    [C128VdcPublicProbeFact]
    public void PublicVdcProgramsDistinguishReadyPolling()
    {
        string directory = Environment.GetEnvironmentVariable("WPFAPP_C128_VDC_TEST_DIR")!;
        foreach (bool poll in new[] { true, false })
        {
            byte[] prg = File.ReadAllBytes(Path.Combine(directory, poll ? "vdctest1.prg" : "vdctest2.prg"));
            Assert.Equal(0x1C01, prg[0] | (prg[1] << 8));
            using var machine = new C128Machine(ReadRoms()!);
            Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal)));
            foreach (var (register, value) in new (byte, byte)[] { (0, 126), (4, 39), (9, 7), (6, 25) })
            {
                machine.Vdc.Select(register);
                machine.Vdc.WriteData(value);
            }
            machine.Vdc.Advance(20_000);
            machine.Bus.LoadRam(0x1C01, prg.AsSpan(2));
            Assert.True(machine.Keyboard.TryEnqueueText("SYS 7181\r"u8));
            Assert.True(RunUntil(machine, () => machine.ReadScreenText().Split("READY.", StringSplitOptions.None).Length >= 3,
                100_000_000), machine.ReadScreenText());
            int written = Enumerable.Range(0, 2048).Count(address => machine.Vdc.ReadVideoRam(address) == 0x66);
            if (poll) Assert.Equal(2048, written);
            else
            {
                output.WriteLine($"Unpolled VDC writes: {written}/2048");
                Assert.InRange(written, 1, 2047);
            }
        }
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

    [C128BlockCyclesProbeFact]
    public void BlockCyclesProbeMeasuresBothSleds()
    {
        byte[] prg = File.ReadAllBytes(Environment.GetEnvironmentVariable("WPFAPP_C128_BLOCK_CYCLES_PROBE")!);
        using var machine = new C128Machine(ReadRoms()!);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal)));
        machine.Bus.LoadRam(0x1C01, prg.AsSpan(2));
        Assert.True(machine.Keyboard.TryEnqueueText("SYS 7424\r"u8));
        Assert.True(RunUntil(machine, () => machine.ActiveCpu.GetRegister("PC") is >= 0x1D00 and < 0x22A5));
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("SYS 7424", StringComparison.Ordinal)
            && machine.ReadScreenText().Split("READY.", StringSplitOptions.None).Length >= 3, 150_000_000), machine.ReadScreenText());
        ReadOnlySpan<byte> counts = [1, 4, 7, 8, 9, 15, 16, 17, 23, 24, 25, 31, 32, 64, 128, 0,
            1, 4, 7, 8, 9, 15, 16, 17, 23, 24, 25, 31, 32, 64, 128, 0];
        int table = prg.AsSpan(2).IndexOf(counts);
        Assert.True(table >= 0);
        int results = 0x1C01 + table + counts.Length;
        int Cycles(int index)
        {
            byte even = machine.Bus.Read8502((ushort)(results + index));
            byte odd = machine.Bus.Read8502((ushort)(results + index + 32));
            Assert.InRange(even, (byte)0, (byte)160);
            Assert.InRange(odd, (byte)0, (byte)160);
            if (even > 2 && odd > 0) Assert.InRange(even - odd, 1, 2);
            return Math.Min(even * 2, odd * 2 + 3);
        }
        for (int i = 0; i < 32; i++)
        {
            int count = counts[i % 16] == 0 ? 256 : counts[i % 16];
            int busy = (count * (i < 16 ? 66 : 120) + 99) / 100;
            Assert.Equal(Math.Max(0, busy - 12), Cycles(i));
        }
        string? output = Environment.GetEnvironmentVariable("WPFAPP_C128_BLOCK_CYCLES_OUTPUT");
        if (output is not null)
            File.WriteAllText(output, string.Join(" ", Enumerable.Range(0, 64)
                .Select(i => machine.Bus.Read8502((ushort)(results + i)).ToString("X2", System.Globalization.CultureInfo.InvariantCulture))));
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

    [C128WriteSweepFact]
    public void WriteSweepReportsWhetherBusyWritesReachedVram()
    {
        byte[] prg = File.ReadAllBytes(Environment.GetEnvironmentVariable("WPFAPP_C128_WRITE_SWEEP")!);
        using var machine = new C128Machine(ReadRoms()!);
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("READY.", StringComparison.Ordinal)));
        // Keep the VDC in the display period throughout the sweep.
        C128Vdc vdc = machine.Vdc;
        vdc.Select(0); vdc.WriteData(126);
        vdc.Select(22); vdc.WriteData(0x70);
        vdc.Select(4); vdc.WriteData(126);
        vdc.Select(9); vdc.WriteData(7);
        vdc.Select(6); vdc.WriteData(127);
        vdc.Advance(100_000);
        Assert.Equal(0, vdc.ReadStatus() & 0x20);
        machine.Bus.LoadRam(0x1C01, prg.AsSpan(2));
        Assert.True(machine.Keyboard.TryEnqueueText("SYS 7424\r"u8));
        Assert.True(RunUntil(machine, () => machine.ReadScreenText().Contains("SYS 7424", StringComparison.Ordinal)
            && machine.ReadScreenText().Split("READY.", StringSplitOptions.None).Length >= 3, 100_000_000), machine.ReadScreenText());
        int signature = prg.AsSpan(2).IndexOf("VDCWS"u8);
        Assert.True(signature >= 0);
        int results = 0x1C01 + signature + 5;
        string[] records = new string[17];
        for (int i = 0; i < 17; i++)
        {
            int record = results + i * 4;
            byte[] bytes = new byte[4];
            for (int j = 0; j < bytes.Length; j++) bytes[j] = machine.Bus.Read8502((ushort)(record + j));
            records[i] = Convert.ToHexString(bytes);
            Assert.Equal(i, machine.Bus.Read8502((ushort)record));
            byte address = machine.Bus.Read8502((ushort)(record + 2));
            byte data = machine.Bus.Read8502((ushort)(record + 3));
            Assert.True(data is 0x5A or 0xA5);
            Assert.Equal(data == 0xA5 ? 1 : 0, address);
            if (i == 0) Assert.Equal(0x5A, data);
            if (i == 16) Assert.Equal(0xA5, data);
        }
        string? output = Environment.GetEnvironmentVariable("WPFAPP_C128_WRITE_SWEEP_OUTPUT");
        if (!string.IsNullOrEmpty(output)) File.WriteAllText(output, string.Join(" ", records));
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

public sealed class C128VdcPublicProbeFactAttribute : FactAttribute
{
    public C128VdcPublicProbeFactAttribute()
    {
        if (C128RealRomTests.ReadRoms() is null || Environment.GetEnvironmentVariable("WPFAPP_C128_VDC_TEST_DIR") is null)
            Skip = "Local C128/C64 ROMs and WPFAPP_C128_VDC_TEST_DIR are required.";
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

public sealed class C128WriteSweepFactAttribute : FactAttribute
{
    public C128WriteSweepFactAttribute()
    {
        if (C128RealRomTests.ReadRoms() is null || Environment.GetEnvironmentVariable("WPFAPP_C128_WRITE_SWEEP") is null)
            Skip = "Local C128/C64 ROMs and WPFAPP_C128_WRITE_SWEEP are required.";
    }
}

public sealed class C128BlockCyclesProbeFactAttribute : FactAttribute
{
    public C128BlockCyclesProbeFactAttribute()
    {
        if (C128RealRomTests.ReadRoms() is null || Environment.GetEnvironmentVariable("WPFAPP_C128_BLOCK_CYCLES_PROBE") is null)
            Skip = "Local C128/C64 ROMs and WPFAPP_C128_BLOCK_CYCLES_PROBE are required.";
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
