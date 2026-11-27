using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Cpu.Mos6502;

public sealed class Cpu6502PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void Step_ShouldMeasureFiveMillionInstructions_AgainstE06Engine()
    {
        const int instructionCount = 5_000_000;
        var cycleBus = new MemoryBus();
        var cycleCpu = new Cpu6502(cycleBus);
        cycleCpu.SetRegister("PC", 0x0200);
        var e06Bus = new MemoryBus();
        var e06Cpu = new Cpu6502Engine(new MemoryAdapter(e06Bus));
        e06Cpu.Reset();
        var e06State = e06Cpu.GetState();
        e06State.PC = 0x0200;
        e06Cpu.SetState(e06State);

        for (var i = 0; i < 10_000; i++)
        {
            cycleCpu.Step();
            e06Cpu.StepInstruction();
        }

        var cycleTime = Time(() => Run(() => _ = cycleCpu.Step(), instructionCount));
        var e06Time = Time(() => Run(e06Cpu.StepInstruction, instructionCount));
        output.WriteLine($"5 mln instrukcji: E06={e06Time.TotalMilliseconds:F1} ms, cyklowy Step={cycleTime.TotalMilliseconds:F1} ms, stosunek={cycleTime / e06Time:F2}x.");
    }

    private static TimeSpan Time(Action action)
    {
        var stopwatch = Stopwatch.StartNew();
        action();
        return stopwatch.Elapsed;
    }

    private static void Run(Action step, int count)
    {
        for (var i = 0; i < count; i++)
            step();
    }

    private sealed class MemoryBus : IBus
    {
        public byte Read(uint address) => (address & 0xFFFF) switch
        {
            0x0200 => 0x4C,
            0x0201 => 0x00,
            0x0202 => 0x02,
            0xFFFC => 0x00,
            0xFFFD => 0x02,
            _ => 0xEA
        };

        public void Write(uint address, byte value) { }
    }

    private sealed class MemoryAdapter(IBus bus) : IMemoryBus
    {
        public byte Read(ushort address) => bus.Read(address);
        public void Write(ushort address, byte value) => bus.Write(address, value);
    }
}
