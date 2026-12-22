using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

public sealed class Cpu80286WaitPerformanceTests(ITestOutputHelper output)
{
    [Theory]
    [Trait("Category", "Performance")]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactMemoryLoop_DoesNotAllocate(bool wait)
    {
        var bus = new TestBus();
        byte[] code = [0xA1, 0x00, 0x02, 0xEB, 0xFB]; // MOV AX,[0200]; JMP 0100
        code.CopyTo(bus.Memory, 0x100);
        var cpu = new Cpu80286(bus, bus, true, wait ? static address => address < 0xA0000 : null);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("IP", 0x100);
        for (var i = 0; i < 1_000; i++) cpu.Step();

        const int steps = 20_000;
        var best = double.MaxValue;
        var bytes = long.MaxValue;
        for (var run = 0; run < 5; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < steps; i++) cpu.Step();
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - before);
            best = Math.Min(best, elapsed);
        }
        output.WriteLine($"80286 exact, RAM wait={wait}: {steps} steps, best of 5 {best:F1} ms, {bytes} B");
        Assert.Equal(0, bytes);
    }

    private sealed class TestBus : IBus, IPortBus
    {
        public byte[] Memory { get; } = new byte[1 << 20];
        public byte Read(uint address) => Memory[address];
        public void Write(uint address, byte value) => Memory[address] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
