using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void Step_LoopWithBswap_ShouldAllocateNothingAndReportThroughput()
    {
        var bus = new FlatBus();
        // 0000:0200: BSWAP EAX; INC AX; JMP 0200.
        byte[] program = [0x66, 0x0F, 0xC8, 0x40, 0xEB, 0xFA];
        for (var index = 0; index < program.Length; index++) bus.Memory[0x200 + index] = program[index];
        var cpu = new Cpu80386(bus, new NullPorts(), Cpu80386Model.I80486DX);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x200);

        for (var warmup = 0; warmup < 10_000; warmup++) cpu.Step();

        const int steps = 4_000_000;
        var best = double.MaxValue;
        var allocated = long.MaxValue;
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

        output.WriteLine($"80486DX BSWAP/INC/JMP {steps:N0} kroków (najlepszy z 5): {best * 1000:F1} ms, {steps / best / 1e6:F2} M kroków/s, alokacje {allocated} B");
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
