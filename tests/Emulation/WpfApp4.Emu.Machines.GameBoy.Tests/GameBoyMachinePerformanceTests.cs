using System.Diagnostics;
using WpfApp4.Emu.Machines.GameBoy;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class GameBoyMachinePerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void MeasureOamWrites()
    {
        var rom = new byte[0x8000];
        rom[0x100] = 0x21; rom[0x101] = 0x00; rom[0x102] = 0xFE; // LD HL,$FE00
        rom[0x103] = 0x77; // LD (HL),A
        rom[0x104] = 0xC3; rom[0x105] = 0x03; rom[0x106] = 0x01; // JP $0103
        var machine = new GameBoyMachine(rom);
        machine.Bus.Write(0xFF40, 0);
        machine.Bus.Write(0xFF26, 0);
        void Run()
        {
            for (int i = 0; i < 1_000_000; i++) machine.StepInstruction();
        }
        Run();
        long best = long.MaxValue, bytes = 0;
        for (int i = 0; i < 5; i++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            Run();
            long elapsed = Stopwatch.GetTimestamp() - start;
            long allocation = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (elapsed < best) { best = elapsed; bytes = allocation; }
        }
        output.WriteLine($"1M OAM write/jump instructions: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F2} ms / {bytes} B.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Performance")]
    public void MeasureOamDma(bool dma)
    {
        var bus = new GameBoyBus();
        bus.Write(0xFF40, 0);
        bus.Write(0xC000, 0x42);
        void Run()
        {
            for (int i = 0; i < 1000; i++)
            {
                if (dma) bus.Write(0xFF46, 0xC0);
                bus.AdvanceTCycles(648);
            }
        }
        Run();
        long best = long.MaxValue, bytes = 0;
        for (int i = 0; i < 5; i++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            Run();
            long elapsed = Stopwatch.GetTimestamp() - start;
            long allocation = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (elapsed < best) { best = elapsed; bytes = allocation; }
        }
        output.WriteLine($"1000 x 648 T, DMA={dma}: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F2} ms / {bytes} B.");
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void RunFrame_ShouldMeasureOneHundredFrames()
    {
        var rom = new byte[0x8000];
        rom[0x100] = 0xC3;
        rom[0x102] = 0x01;
        var machine = new GameBoyMachine(rom);
        machine.Bus.Write(0xFF26, 0);
        for (int i = 0; i < 10; i++) machine.RunFrame();
        var best = TimeSpan.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 100; i++) machine.RunFrame();
            watch.Stop();
            if (watch.Elapsed < best) best = watch.Elapsed;
        }
        output.WriteLine($"100 frames: best-of-3 = {best.TotalMilliseconds:F1} ms.");
    }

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
