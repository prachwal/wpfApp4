using System.Diagnostics;
using Xunit.Abstractions;
using WpfApp4.Emu.Machines.Trs80;

namespace WpfApp4.Emu.Machines.Trs80.Tests;

public sealed class Trs80AudioPerformanceTests(ITestOutputHelper output)
{
    private const int Advances = 1_000_000;
    private const int CyclesPerAdvance = 256;

    [Fact]
    public void CassettePortAdvanceBestOfFive()
    {
        Trs80CassettePort port = new();
        for (int i = 0; i < 100_000; i++)
        {
            port.Advance(CyclesPerAdvance);
        }

        long bestTicks = long.MaxValue;
        long bestBytes = long.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch stopwatch = Stopwatch.StartNew();
            for (int i = 0; i < Advances; i++)
            {
                port.Advance(CyclesPerAdvance);
            }

            stopwatch.Stop();
            bestTicks = Math.Min(bestTicks, stopwatch.ElapsedTicks);
            bestBytes = Math.Min(bestBytes, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        double seconds = (double)bestTicks / Stopwatch.Frequency;
        output.WriteLine($"best={seconds:F6}s advances/s={Advances / seconds:F0} cycles/s={Advances * CyclesPerAdvance / seconds:F0} allocated={bestBytes} B");
    }

    [Fact]
    public void CassettePortAdvanceWithAudioBestOfFive()
    {
        Trs80CassettePort port = new();
        port.SetAudioEnabled(true);
        for (int i = 0; i < 100_000; i++)
        {
            port.Advance(CyclesPerAdvance);
        }

        long bestTicks = long.MaxValue;
        long bestBytes = long.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            port.Reset();
            port.SetAudioEnabled(true);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch stopwatch = Stopwatch.StartNew();
            for (int i = 0; i < Advances; i++)
            {
                port.Advance(CyclesPerAdvance);
            }

            stopwatch.Stop();
            bestTicks = Math.Min(bestTicks, stopwatch.ElapsedTicks);
            bestBytes = Math.Min(bestBytes, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        double seconds = (double)bestTicks / Stopwatch.Frequency;
        output.WriteLine($"audio best={seconds:F6}s advances/s={Advances / seconds:F0} cycles/s={Advances * CyclesPerAdvance / seconds:F0} allocated={bestBytes} B");
    }
}
