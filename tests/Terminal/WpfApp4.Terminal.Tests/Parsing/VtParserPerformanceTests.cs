using System.Diagnostics;
using System.Text;
using WpfApp4.Terminal.Tests.Vectors;
using Xunit.Abstractions;

namespace WpfApp4.Terminal.Tests.Parsing;

public sealed class VtParserPerformanceTests(ITestOutputHelper output)
{
    private const int ChunkRepeats = 64;
    private const int ChunksPerRun = 128;
    private const int Runs = 5;

    [Fact]
    [Trait("Category", "Perf")]
    public void Feed_ShouldParseMixedScreenTrafficAboveOneMiBPerSecond_WithoutAllocations()
    {
        // Arrange: text, SGR, CUP, erase and line feeds, the usual traffic of a full-screen application.
        string unit = "\u001b[1;32mHello, VT100 world!\u001b[0m\u001b[5;10H\u001b[K\u001b#8\r\n";
        byte[] chunk = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(unit, ChunkRepeats)));
        var harness = new TerminalHarness();
        harness.Feed(chunk);
        double bestMiBPerSecond = 0;
        long allocated = 0;

        // Act: best of several runs, measured on the same machine and method.
        for (int run = 0; run < Runs; run++)
        {
            var stopwatch = new Stopwatch();
            long before = GC.GetAllocatedBytesForCurrentThread();
            stopwatch.Start();
            for (int index = 0; index < ChunksPerRun; index++) harness.Feed(chunk);
            stopwatch.Stop();
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            double mebibytes = (double)chunk.Length * ChunksPerRun / 1024 / 1024;
            bestMiBPerSecond = Math.Max(bestMiBPerSecond, mebibytes / stopwatch.Elapsed.TotalSeconds);
        }

        output.WriteLine($"VT parser + screen: {bestMiBPerSecond:F2} MiB/s (best of {Runs}), allocated {allocated} bytes.");

        // Assert
        bestMiBPerSecond.Should().BeGreaterThanOrEqualTo(1);
        allocated.Should().Be(0);
    }
}
