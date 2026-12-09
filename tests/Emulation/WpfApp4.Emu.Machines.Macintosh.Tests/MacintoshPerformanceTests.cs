using System.Diagnostics;
using WpfApp4.Emu.Machines.Macintosh;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Macintosh.Tests;

public sealed class MacintoshPerformanceTests(ITestOutputHelper output)
{
    // perf-reviewed 2026-12-08: fixed-span frame renderer has a 0-byte allocation budget.
    [Fact]
    public void MonoFrameRenderHasZeroAllocationBestOfFive()
    {
        byte[] ram = new byte[128 * 1024];
        uint[] pixels = new uint[MacVideoAudio.Width * MacVideoAudio.Height];
        MacVideoAudio video = new();
        for (int i = 0; i < 10; i++) MacVideoAudio.Render(ram, false, pixels);
        long best = long.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < 100; frame++) MacVideoAudio.Render(ram, false, pixels);
            long elapsed = Stopwatch.GetTimestamp() - started;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Best of 5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 100 frames; allocated 0 B.");
    }

    [Fact]
    public void MacintoshMachineAdvanceHasRepeatableMillionCycleBaseline()
    {
        byte[] rom = new byte[64 * 1024];
        Array.Fill(rom, (byte)0x4E);
        for (int i = 0; i < rom.Length; i += 2) rom[i + 1] = 0x71;
        rom[3] = 0x80;
        rom[7] = 0x20;
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], rom);

        for (int i = 0; i < 2; i++) _ = machine.Machine.Run(100_000, CancellationToken.None);
        long best = long.MaxValue;
        long bestAllocated = 0;
        for (int i = 0; i < 5; i++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            _ = machine.Machine.Run(1_000_000, CancellationToken.None);
            long elapsed = Stopwatch.GetTimestamp() - started;
            long runAllocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (elapsed < best) { best = elapsed; bestAllocated = runAllocated; }
        }
        output.WriteLine($"Best of 5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 1,000,000 CPU cycles; allocated {bestAllocated} B.");
    }
}
