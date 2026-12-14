using System.Diagnostics;
using System.Globalization;
using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Machines.Cpc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Cpc.Tests;

public sealed class CpcPerformanceBenchmarkTests(ITestOutputHelper output)
{
    private sealed class FlatRamBus : IBus, IPortBus
    {
        public readonly byte[] Ram = new byte[65536];
        public byte Read(uint address) => Ram[address & 0xFFFF];
        public void Write(uint address, byte value) => Ram[address & 0xFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    [Fact]
    public void Benchmark_Z80_And_Cpc6128_And_Ay38910_Throughput()
    {
        // 1. Pure Z80 tight loop benchmark (INC A; ADD A,B; DJNZ -4; JR -6)
        FlatRamBus bus = new();
        // 0000: 06 00 (LD B,0)  0002: 3C (INC A)  0003: 80 (ADD A,B)  0004: 10 FC (DJNZ 0002)  0006: 18 F8 (JR 0000)
        byte[] prog = [0x06, 0x00, 0x3C, 0x80, 0x10, 0xFC, 0x18, 0xF8];
        Array.Copy(prog, bus.Ram, prog.Length);

        CpuZ80 z80 = new(bus, bus);
        z80.Reset();
        // Warmup
        for (int i = 0; i < 50_000; i++) z80.Step();

        long startCycles = z80.TotalCycles;
        Stopwatch sw = Stopwatch.StartNew();
        const int z80Steps = 1_000_000;
        for (int i = 0; i < z80Steps; i++) z80.Step();
        sw.Stop();
        long executedZ80Cycles = z80.TotalCycles - startCycles;
        double z80Mhz = executedZ80Cycles / sw.Elapsed.TotalSeconds / 1_000_000.0;
        double z80Mips = z80Steps / sw.Elapsed.TotalSeconds / 1_000_000.0;

        // 2. Full Amstrad CPC 6128 machine benchmark (100 frames = 8,000,000 cycles @ 4 MHz)
        string? romPath = FindRom("cpc6128.rom");
        string? amsdosPath = FindRom("amsdos.rom");
        byte[] rom32k = romPath is not null ? File.ReadAllBytes(romPath) : new byte[32768];
        byte[]? amsdos = amsdosPath is not null ? File.ReadAllBytes(amsdosPath) : null;
        if (romPath is null)
        {
            // Minimal Z80 loop at $0000 if ROM not present
            Array.Copy(prog, rom32k, prog.Length);
        }

        BuiltMachine built = CpcMachine.Create(CpcModel.Cpc6128, rom32k, amsdos, fiftyHz: true, ddi1: false, drives: 1);
        built.Machine.Reset();
        // Warmup 20 frames
        for (int f = 0; f < 20; f++) built.Machine.Run(80_000, CancellationToken.None);

        const int benchFrames = 100;
        long cpcStartCycles = built.Machine.TotalCpuCycles;
        sw.Restart();
        for (int f = 0; f < benchFrames; f++)
        {
            built.Machine.Run(80_000, CancellationToken.None);
        }
        sw.Stop();
        long cpcCycles = built.Machine.TotalCpuCycles - cpcStartCycles;
        double cpcFps = benchFrames / sw.Elapsed.TotalSeconds;
        double cpcMhz = cpcCycles / sw.Elapsed.TotalSeconds / 1_000_000.0;
        double cpcRealtimePct = cpcFps / 50.0 * 100.0;

        // 3. AY-3-8910 synthesis benchmark (4 seconds of 1 MHz AY audio)
        Ay38910 ay = new(1_000_000, AyVariant.Ay38910);
        ay.Write(0, 0x80);
        ay.Write(7, 0x38);
        ay.Write(8, 0x0F);
        ay.Advance(50_000); // warmup

        sw.Restart();
        const int ayChunks = 200;
        for (int i = 0; i < ayChunks; i++) ay.Advance(20_000); // 4,000,000 cycles = 4s of 1 MHz AY
        sw.Stop();
        double ayMhz = (ayChunks * 20_000.0) / sw.Elapsed.TotalSeconds / 1_000_000.0;

        string report = string.Create(
            CultureInfo.InvariantCulture,
            $"PERF_BASELINE | Z80: {z80Mhz:F2} MHz ({z80Mips:F2} MIPS) | CPC6128: {cpcFps:F1} FPS ({cpcRealtimePct:F0}% RT, {cpcMhz:F2} MHz) | AY-3-8910: {ayMhz:F2} MHz");
        output.WriteLine(report);
        Assert.True(cpcFps > 0);
        Assert.True(z80Mhz > 0);
        Assert.True(ayMhz > 0);
    }

    private static string? FindRom(string fileName)
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            string path = Path.Combine(dir, "roms", "amstrad-cpc", fileName);
            if (File.Exists(path)) return path;
            dir = Directory.GetParent(dir)?.FullName;
        }
        return null;
    }
}

