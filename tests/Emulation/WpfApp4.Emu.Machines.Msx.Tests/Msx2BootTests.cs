using System.Diagnostics;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Devices.V9938;
using WpfApp4.Emu.Cpu.Z80;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Msx.Tests;

public sealed class CbiosMsx2FactAttribute : FactAttribute
{
    public static string? FirmwareDirectory()
    {
        string? configured = Environment.GetEnvironmentVariable("MSX2_CBIOS_DIR");
        if (!string.IsNullOrEmpty(configured)) return configured;
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "msx");
            if (File.Exists(Path.Combine(candidate, "cbios_main_msx2.rom"))
                && File.Exists(Path.Combine(candidate, "cbios_logo_msx2.rom"))
                && File.Exists(Path.Combine(candidate, "cbios_sub.rom"))) return candidate;
            directory = directory.Parent;
        }
        return null;
    }

    public CbiosMsx2FactAttribute()
    {
        if (FirmwareDirectory() is null) Skip = "Local C-BIOS MSX2 firmware is required.";
    }
}

public sealed class Msx2BootTests
{
    private readonly ITestOutputHelper _output;
    public Msx2BootTests(ITestOutputHelper output) => _output = output;

    [Fact]
    [Trait("Category", "Performance")]
    public void MeasureVramSlotAccess()
    {
        var vdp = new V9938();
        vdp.Write(1, 6); vdp.Write(1, 0x80);
        vdp.Write(1, 0x40); vdp.Write(1, 0x81);
        static void Run(V9938 device)
        {
            for (int i = 0; i < 100_000; i++) { device.Write(0, (byte)i); device.Advance(10); }
        }
        Run(vdp);
        long best = long.MaxValue, bytes = long.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            Run(vdp);
            best = Math.Min(best, Stopwatch.GetTimestamp() - start);
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - allocated);
        }
        _output.WriteLine($"V9938 100k accesses: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F2} ms / {bytes} B");
        Assert.Equal(0, bytes);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void MeasurePortSynchronization()
    {
        static void Run(bool synchronize, bool m1Wait)
        {
            byte[] bios = new byte[0x8000];
            byte[] program = [0xD3, 0x98, 0xC3, 0x00, 0x00]; // OUT (98h),A; JP 0
            program.CopyTo(bios, 0);
            var bus = new MsxBus(new MsxMemory(bios, msx2: true, subRom: new byte[0x4000]),
                new MsxKeyboard(MsxKeyboard.ForBios(bios)));
            var cpu = new CpuZ80(bus, bus) { M1Wait = m1Wait };
            if (synchronize) cpu.PortAccessStarting = bus.SynchronizePortAccess;
            for (int i = 0; i < 20_000; i++) bus.Advance(cpu.Step().Cycles);
        }
        Run(false, false); Run(true, false); Run(true, true);
        long baseline = long.MaxValue, synchronized = long.MaxValue, waited = long.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            long start = Stopwatch.GetTimestamp(); Run(false, false);
            baseline = Math.Min(baseline, Stopwatch.GetTimestamp() - start);
            start = Stopwatch.GetTimestamp(); Run(true, false);
            synchronized = Math.Min(synchronized, Stopwatch.GetTimestamp() - start);
            start = Stopwatch.GetTimestamp(); Run(true, true);
            waited = Math.Min(waited, Stopwatch.GetTimestamp() - start);
        }
        _output.WriteLine($"MSX2 20k steps, sync off/on/M1: {Stopwatch.GetElapsedTime(0, baseline).TotalMilliseconds:F2} / {Stopwatch.GetElapsedTime(0, synchronized).TotalMilliseconds:F2} / {Stopwatch.GetElapsedTime(0, waited).TotalMilliseconds:F2} ms");
    }

    [Fact]
    public void SyntheticBios_ProgramsMapperAndVdpThroughMachinePorts()
    {
        byte[] bios = new byte[0xC000];
        // Select slot 3 for page 1, select subslot 2, map segment 17, then write VRAM.
        byte[] program = [0x3E, 0xC0, 0xD3, 0xA8, 0x3E, 0xAA, 0x32, 0xFF, 0xFF,
            0x3E, 0x11, 0xD3, 0xFD, 0x3E, 0x06, 0xD3, 0x99, 0x3E, 0x80, 0xD3, 0x99,
            0x3E, 0x00, 0xD3, 0x99, 0x3E, 0x40, 0xD3, 0x99, 0x3E, 0xAB, 0xD3, 0x98, 0x76];
        program.CopyTo(bios, 0);
        var built = MsxMachine.Create(bios, msx2SubRom: new byte[0x4000]);
        built.Machine.Run(2000, CancellationToken.None);
        var bus = Assert.IsType<MsxBus>(built.Machine.Bus);
        Assert.Equal(0xF1, bus.In(0xFD));
        Assert.Equal(0xAB, bus.Vdp2!.Vram[0]);
        Assert.Equal(12, bus.Vdp2.Mode);
    }

    [CbiosMsx2Fact]
    public void CbiosMsx2_BootsWhenLocalFirmwareIsAvailable()
    {
        string directory = CbiosMsx2FactAttribute.FirmwareDirectory()!;
        byte[] main = File.ReadAllBytes(Path.Combine(directory, "cbios_main_msx2.rom"));
        byte[] logo = File.ReadAllBytes(Path.Combine(directory, "cbios_logo_msx2.rom"));
        byte[] sub = File.ReadAllBytes(Path.Combine(directory, "cbios_sub.rom"));
        var built = MsxMachine.Create([.. main, .. logo], msx2SubRom: sub);
        var bus = Assert.IsType<MsxBus>(built.Machine.Bus);
        built.Machine.Run(MsxModel.CyclesPerFrame * 180L, CancellationToken.None);
        var frame = new uint[bus.FrameSize.Width * bus.FrameSize.Height];
        Assert.True(bus.CopyFrameTo(frame) > 0);
        Assert.True(bus.Vdp2!.Registers[1] is var r1 && (r1 & 0x40) != 0);
        Assert.True(frame.Distinct().Count() > 1);
        _output.WriteLine($"C-BIOS screen mode {bus.Vdp2.Mode}, distinct colors {frame.Distinct().Count()}");
    }

    [Fact]
    public void RenderBenchmark_BestOfFiveAllocatesNoMemory()
    {
        var legacy = new Tms9918a();
        legacy.Write(1, 0x40); legacy.Write(1, 0x81);
        var vdp = new V9938();
        vdp.Write(1, 6); vdp.Write(1, 0x80);
        vdp.Write(1, 0x40); vdp.Write(1, 0x81);
        vdp.Write(1, 2); vdp.Write(1, 0x88);
        byte[] indices = new byte[Tms9918a.FrameSize];
        uint[] pixels = new uint[V9938.FrameSize];
        void Legacy() { for (int line = 0; line < 192; line++) legacy.RenderLine(indices, line); }
        void Msx2() { for (int line = 0; line < 192; line++) vdp.RenderLine(pixels, line); }
        static (long Ticks, long Bytes) Measure(Action render)
        {
            render();
            long best = long.MaxValue, minBytes = long.MaxValue;
            for (int pass = 0; pass < 5; pass++)
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int frame = 0; frame < 10; frame++) render();
                long elapsed = Stopwatch.GetTimestamp() - start;
                bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                best = Math.Min(best, elapsed);
                minBytes = Math.Min(minBytes, bytes);
            }
            return (best, minBytes);
        }
        var a = Measure(Legacy);
        var b = Measure(Msx2);
        _output.WriteLine($"10 frames best of five: TMS {a.Ticks * 1000.0 / Stopwatch.Frequency:F2} ms / {a.Bytes} B, V9938 {b.Ticks * 1000.0 / Stopwatch.Frequency:F2} ms / {b.Bytes} B");
        Assert.Equal(0, a.Bytes);
        Assert.Equal(0, b.Bytes);
    }
}
