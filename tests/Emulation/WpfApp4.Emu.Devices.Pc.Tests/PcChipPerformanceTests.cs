using System.Diagnostics;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Pc;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Devices.Pc.Tests;

/// <summary>Układy PC w pętli zegara: krok nie może alokować pamięci (AGENTS.md, Emulation Performance).</summary>
public sealed class PcChipPerformanceTests(ITestOutputHelper output)
{
    private const int CycleCount = 10_000_000;

    [Fact]
    [Trait("Category", "Performance")]
    public void Pit8253Advance_ShouldNotAllocate_WhenCountingTenMillionCycles()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x36); // kanał 0, zapis LSB/MSB, tryb 3
        pit.Out(0x40, 0x00);
        pit.Out(0x40, 0x10);
        pit.Advance(1_000); // rozgrzanie

        var stopwatch = new Stopwatch();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        stopwatch.Start();
        pit.Advance(CycleCount);
        stopwatch.Stop();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;

        output.WriteLine($"PIT 8253: {CycleCount:N0} taktów w {stopwatch.Elapsed.TotalMilliseconds:F1} ms, alokacje {bytes} B");
        bytes.Should().Be(0);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void Ppi8255Advance_ShouldNotAllocate_WhenKeyboardIsIdle()
    {
        var ppi = new Ppi8255(ibm5150: true);
        ppi.TryEnqueueKeyScanCodes([0x1E, 0x9E]);
        ppi.Advance(1_000);

        var allocated = GC.GetAllocatedBytesForCurrentThread();
        ppi.Advance(CycleCount);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;

        output.WriteLine($"PPI 8255: {CycleCount:N0} taktów, alokacje {bytes} B");
        bytes.Should().Be(0);
    }
}
