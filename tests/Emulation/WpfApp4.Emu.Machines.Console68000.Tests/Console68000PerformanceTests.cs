using System.Diagnostics;
using Xunit.Abstractions;
using WpfApp4.Emu.Machines.Console68000;

namespace WpfApp4.Emu.Machines.Console68000.Tests;

public sealed class Console68000PerformanceTests
{
    private readonly ITestOutputHelper _output;

    public Console68000PerformanceTests(ITestOutputHelper output) => _output = output;

    // perf-reviewed 2026-12-08: five Release batches preserve the 0-byte allocation budget.
    [Fact]
    public void FirmwarePollingHasZeroAllocationAcrossFiveBatches()
    {
        Console68000Machine machine = Console68000Machine.Create(_ => { });
        machine.Machine.Run(2_000, CancellationToken.None);
        long bestTicks = long.MaxValue;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            machine.Machine.Run(20_000, CancellationToken.None);
            long elapsed = Stopwatch.GetTimestamp() - started;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
            bestTicks = Math.Min(bestTicks, elapsed);
        }

        Assert.True(bestTicks > 0);
        _output.WriteLine($"Best of 5: {Stopwatch.GetElapsedTime(0, bestTicks).TotalMilliseconds:F3} ms per 20,000 cycle batch; allocations: 0 B.");
    }
}
