using System.Diagnostics;
using WpfApp4.Emu.Machines.C128;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.C128.Tests;

public sealed class C128PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void VdcRender_BestOfFive_AllocatesNothing()
    {
        var vdc = new C128Vdc(0x10000);
        vdc.Select(1); vdc.WriteData(80);
        vdc.Select(28); vdc.WriteData(0x10);
        vdc.Select(9); vdc.WriteData(7);
        vdc.Select(25); vdc.WriteData(0x40);
        byte[] frame = new byte[C128Vdc.Width * C128Vdc.Height];
        for (int i = 0; i < 3; i++) vdc.Render(frame);
        long bestTicks = long.MaxValue, bestBytes = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long start = Stopwatch.GetTimestamp(), before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) vdc.Render(frame);
            bestBytes = Math.Min(bestBytes, GC.GetAllocatedBytesForCurrentThread() - before);
            bestTicks = Math.Min(bestTicks, Stopwatch.GetTimestamp() - start);
        }
        output.WriteLine($"20 VDC frames: {bestTicks * 1000.0 / Stopwatch.Frequency:F2} ms, {bestBytes} B.");
        Assert.Equal(0, bestBytes);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void Z80Loop_BestOfFive_ReportsTimeAndLimitsFrameAllocations()
    {
        byte[] system = new byte[0x4000];
        system[0x1000] = 0xC3; // JP $0000
        var machine = new C128Machine(new(new byte[0x8000], system, new byte[0x2000], new byte[0x2000], new byte[0x2000]));
        static void Run(C128Machine machine, int count)
        {
            for (int i = 0; i < count; i++) _ = machine.Step();
        }

        Run(machine, 2048);
        long bestBytes = long.MaxValue, bestTicks = long.MaxValue;
        const int steps = 20000;
        for (int pass = 0; pass < 5; pass++)
        {
            long start = Stopwatch.GetTimestamp();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Run(machine, steps);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            long ticks = Stopwatch.GetTimestamp() - start;
            bestBytes = Math.Min(bestBytes, bytes);
            bestTicks = Math.Min(bestTicks, ticks);
        }
        double ms = bestTicks * 1000.0 / Stopwatch.Frequency;
        output.WriteLine($"{steps} Z80 instructions: {ms:F2} ms, {bestBytes} allocated bytes.");
        // The shared VIC frame capture publishes a frame object at frame boundaries.
        Assert.InRange(bestBytes, 0, 1024);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void BusHotPath_BestOfFive_AllocatesNothing()
    {
        var bus = new C128Bus(new(new byte[0x8000], new byte[0x4000], new byte[0x2000], new byte[0x2000], new byte[0x2000]));
        static void Run(C128Bus bus)
        {
            for (int i = 0; i < 4096; i++)
            {
                ushort address = (ushort)(0x2000 + (i & 0xFFF));
                bus.Write8502(address, (byte)i);
                _ = bus.Read8502(address);
                _ = bus.ReadZ80(address);
            }
        }
        Run(bus);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Run(bus);
            best = Math.Min(best, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, best);
    }
}
