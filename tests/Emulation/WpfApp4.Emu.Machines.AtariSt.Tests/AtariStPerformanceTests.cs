using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Machines.AtariSt;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.AtariSt.Tests;

public sealed class AtariStPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void ShifterFrameRenderHasZeroAllocationBestOfFive()
    {
        AtariStShifter shifter = new();
        byte[] ram = new byte[1024 * 1024];
        uint[] frame = new uint[AtariStShifter.Width * AtariStShifter.Height];
        shifter.Render(ram, frame);
        long best = long.MaxValue;
        long allocated = 0;
        for (int sample = 0; sample < 5; sample++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int frameIndex = 0; frameIndex < 20; frameIndex++) shifter.Render(ram, frame);
            long elapsed = Stopwatch.GetTimestamp() - start;
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (elapsed < best) best = elapsed;
        }
        double milliseconds = Stopwatch.GetElapsedTime(0, best).TotalMilliseconds;
        output.WriteLine($"Best of 5: {milliseconds:F3} ms / 20 Shifter frames; allocated {allocated} B.");
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void MfpTimerDAdvanceWithoutUsartWorkHasZeroAllocationBestOfFive()
    {
        const int callsPerSample = 500_000;
        const int rounds = 3;
        Mfp68901 mfp = new();
        mfp.Write(0x12, 2);
        mfp.Write(0x0E, 1); // Timer D running; USART stays disabled.
        for (int round = 0; round < rounds; round++)
        {
            for (int warmup = 0; warmup < 10_000; warmup++) ((IDevice)mfp).Advance(128);
            long best = long.MaxValue;
            long allocated = 0;
            for (int sample = 0; sample < 5; sample++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int call = 0; call < callsPerSample; call++) ((IDevice)mfp).Advance(128);
                long elapsed = Stopwatch.GetTimestamp() - start;
                allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (elapsed < best) best = elapsed;
            }
            double milliseconds = Stopwatch.GetElapsedTime(0, best).TotalMilliseconds;
            output.WriteLine($"Round {round + 1} best of 5: {milliseconds:F3} ms / {callsPerSample} MFP Timer-D batches; allocated {allocated} B.");
            Assert.Equal(0, allocated);
        }
    }
}
