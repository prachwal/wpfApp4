using System.Diagnostics;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>AtBus hot paths (device advance, port I/O, Machine.Run): no allocation, and numbers for the before/after comparison of T15 stage 2.</summary>
public sealed class AtBusPerformanceTests(ITestOutputHelper output)
{
    private static BuiltMachine Build(long clockHz, bool com1)
    {
        var bios = PcAtMachine.CreateTestBios();
        bios[0] = 0xEB; // JMP $: Machine.Run advances the devices
        bios[1] = 0xFE;
        return PcAtMachine.Create(new MachineProfile("ps2-286", "80286", clockHz, [], [], []), bios,
            new PcAtHardware(Com1: com1, SerialMouse: com1, CmosDirectory: AtTestSupport.TempCmosDirectory()));
    }

    private (double Ms, long Bytes) Best(string name, Action body)
    {
        body();
        var best = double.MaxValue;
        var bytes = long.MaxValue;
        var stopwatch = new Stopwatch();
        for (var run = 0; run < 5; run++)
        {
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            stopwatch.Restart();
            body();
            stopwatch.Stop();
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, stopwatch.Elapsed.TotalMilliseconds);
        }

        output.WriteLine($"{name}: best of 5 = {best:F1} ms, allocations {bytes} B");
        return (best, bytes);
    }

    [Theory]
    [Trait("Category", "Performance")]
    [InlineData(6_000_000L, false)]
    [InlineData(10_000_000L, false)]
    [InlineData(10_000_000L, true)]
    public void Advance_PortIo_AndRun_DoNotAllocate(long clockHz, bool com1)
    {
        var built = Build(clockHz, com1);
        var bus = (AtBus)built.Machine.Bus;

        var advance = Best($"AtBus.Advance(6) x 5 M @ {clockHz} Hz, com1={com1}", () => { for (var i = 0; i < 5_000_000; i++) bus.Advance(6); });
        var ports = Best($"AtBus.In/Out unknown port x 5 M @ {clockHz} Hz, com1={com1}", () =>
        {
            for (var i = 0; i < 5_000_000; i++) { bus.Out(0x92, 0x00); _ = bus.In(0x92); _ = bus.In(0x378); }
        });
        var run = Best($"Machine.Run 3 M cycles (JMP $) @ {clockHz} Hz, com1={com1}", () => built.Machine.Run(3_000_000, CancellationToken.None));

        Assert.Equal(0, advance.Bytes);
        Assert.Equal(0, ports.Bytes);
        Assert.Equal(0, run.Bytes);
    }
}
