using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386BlockCachePerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void TryGet_RepeatedSixteenNopBlock_ShouldReportBestOfFive()
    {
        var cpu = new Cpu80386(new TestBus(), new NullPorts());
        byte[] codePage = new byte[4096];
        Array.Fill(codePage, (byte)0x90);
        Span<DecodedBlockInstruction> block = stackalloc DecodedBlockInstruction[16];
        Assert.True(cpu.TryBuildDecodedBlock(codePage, 0, 0x200, 0xFFFF, 1, 0x10, 0x20000, block, out var metadata));

        var key = new DecodedBlockCacheKey(0x10, 0x20000, 0x200, 0, 0xFFFF, 1, false, false, false, false, true);
        var cache = new DecodedBlockCache();
        Assert.True(cache.TryStore(key, metadata, codePage, block[..metadata.InstructionCount]));
        for (var warmup = 0; warmup < 10_000; warmup++)
            Assert.True(cache.TryGet(key, codePage, block, out _));

        const int lookups = 250_000;
        var times = new double[5];
        var allocations = long.MaxValue;
        var stopwatch = new Stopwatch();
        for (var run = 0; run < times.Length; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            stopwatch.Restart();
            var allHits = true;
            for (var lookup = 0; lookup < lookups; lookup++)
                allHits &= cache.TryGet(key, codePage, block, out _);
            stopwatch.Stop();
            allocations = Math.Min(allocations, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.True(allHits);
            times[run] = stopwatch.Elapsed.TotalMilliseconds;
        }

        Array.Sort(times);
        output.WriteLine($"Decoded block cache, {lookups:N0} validations: best {times[0]:F2} ms, median {times[2]:F2} ms, {lookups / (times[0] / 1000d) / 1e6:F2} M lookups/s, best-run allocations {allocations} B");
        Assert.Equal(0, allocations);
    }

    private sealed class TestBus : IBus
    {
        public byte Read(uint address) => 0;
        public void Write(uint address, byte value) { }
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
