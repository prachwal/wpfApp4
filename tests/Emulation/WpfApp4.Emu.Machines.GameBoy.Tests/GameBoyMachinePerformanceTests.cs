using System.Diagnostics;
using WpfApp4.Emu.Machines.GameBoy;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class GameBoyMachinePerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void StepInstruction_ShouldMeasureOneMillionInstructionsWithDevicesClocked()
    {
        const int instructionCount = 1_000_000;
        var rom = new byte[0x8000];
        rom[0x100] = 0xC3; // JP $0100
        rom[0x101] = 0x00;
        rom[0x102] = 0x01;
        var machine = new GameBoyMachine(rom);
        // Fixed device state, independent of what Reset leaves behind: LCD on (PPU measured), APU off.
        machine.Bus.Write(0xFF40, 0x91);
        machine.Bus.Write(0xFF26, 0);
        for (var i = 0; i < 10_000; i++) machine.StepInstruction();

        var best = TimeSpan.MaxValue;
        long bestAllocated = 0;
        for (var run = 0; run < 3; run++)
        {
            var stopwatch = new Stopwatch();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            stopwatch.Start();
            for (var i = 0; i < instructionCount; i++) machine.StepInstruction();
            stopwatch.Stop();
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (stopwatch.Elapsed < best)
            {
                best = stopwatch.Elapsed;
                bestAllocated = allocated;
            }
        }

        output.WriteLine($"1 mln instrukcji Game Boy z taktowaniem urządzeń: best-of-3 = {best.TotalMilliseconds:F1} ms, {bestAllocated} B.");
    }
}
