using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

/// <summary>Benchmark w stylu Cpu80286PerformanceTests: pętla INC/ADD/MOV/JMP w trybie rzeczywistym (z prefiksem 32-bit i bez), bez alokacji na krok.</summary>
public sealed class Cpu80386PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void Step_LoopOfAluOps_ShouldAllocateNothingAndReportThroughput()
    {
        var bus = new FlatBus();
        // 0000:0200: INC AX; ADD EBX,EAX (66 01 C3); MOV [0300],AX (A3 00 03); JMP short 0200
        byte[] program = [0x40, 0x66, 0x01, 0xC3, 0xA3, 0x00, 0x03, 0xEB, 0xF7];
        for (var index = 0; index < program.Length; index++) bus.Memory[0x200 + index] = program[index];
        var cpu = new Cpu80386(bus, new NullPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x200);

        for (var warmup = 0; warmup < 10_000; warmup++) cpu.Step();

        const int steps = 4_000_000;
        var best = double.MaxValue;
        var allocated = long.MaxValue; // best run: a tier-up JIT in a loaded full-suite run may allocate once; steady state must be 0
        var clock = new Stopwatch();
        for (var run = 0; run < 5; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            clock.Restart();
            for (var step = 0; step < steps; step++) cpu.Step();
            clock.Stop();
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            best = Math.Min(best, clock.Elapsed.TotalSeconds);
        }

        output.WriteLine($"80386 {steps:N0} kroków (najlepszy z 5): {best * 1000:F1} ms, {steps / best / 1e6:F2} M kroków/s, alokacje {allocated} B");
        Assert.Equal(0, allocated);
    }

    private sealed class FlatBus : IBus
    {
        public readonly byte[] Memory = new byte[0x1000000];
        public byte Read(uint address) => Memory[address & 0xFFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFFF] = value;
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
