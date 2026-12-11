using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Lr35902;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Cpu.Lr35902;

public sealed class Lr35902PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void Step_ShouldMeasureFiveMillionInstructions()
    {
        const int instructionCount = 5_000_000;
        var cpu = new Lr35902Cpu(new LoopBus());
        cpu.Reset();
        for (var i = 0; i < 10_000; i++) cpu.Step();

        var best = TimeSpan.MaxValue;
        for (var run = 0; run < 3; run++)
        {
            var elapsed = Measure(() =>
            {
                for (var i = 0; i < instructionCount; i++) cpu.Step();
            });
            if (elapsed < best) best = elapsed;
        }

        output.WriteLine($"5 mln instrukcji LR35902: najlepszy z 3 przebiegów = {best.TotalMilliseconds:F1} ms.");
    }

    private static TimeSpan Measure(Action action)
    {
        var stopwatch = Stopwatch.StartNew();
        action();
        return stopwatch.Elapsed;
    }

    private sealed class LoopBus : IBus
    {
        public byte Read(uint address) => (address & 0xFFFF) switch
        {
            0x0100 => 0xC3, // JP $0100
            0x0101 => 0x00,
            0x0102 => 0x01,
            0xFFFF or 0xFF0F => 0,
            _ => 0xFF
        };

        public void Write(uint address, byte value) { }
    }
}
