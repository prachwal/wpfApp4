using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class FpuPerformanceTests(ITestOutputHelper output)
{
    private sealed class Host : IBus, ICoprocessorHost
    {
        public ushort AX { get; set; }
        public ushort CodeSegment => 0;
        public ushort InstructionOffset => 0;
        public int LinearAddress(ushort segment, ushort offset) => (segment << 4) + offset;
        public byte Read(uint address) => 0;
        public void Write(uint address, byte value) { }
    }

    [Fact]
    public void StoreReal32_ShouldNotAllocate()
    {
        var host = new Host();
        var state = new Fpu8087State();
        state.Stack[0] = 1.25;
        state.SlotOccupied[0] = true;
        var fpu = new Fpu8087(state, host, host);
        static void Run(Fpu8087 fpu, int count)
        {
            for (var i = 0; i < count; i++)
            {
                fpu.Execute(0xD9, 0x16, new RmOperand(0, 0x100)); // FST m32
                fpu.Elapse(3);
            }
        }

        Run(fpu, 20_000);
        var bestTicks = long.MaxValue;
        var bestBytes = long.MaxValue;
        for (var pass = 0; pass < 5; pass++)
        {
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var ticks = System.Diagnostics.Stopwatch.GetTimestamp();
            Run(fpu, 1_000_000);
            ticks = System.Diagnostics.Stopwatch.GetTimestamp() - ticks;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            bestTicks = Math.Min(bestTicks, ticks);
            bestBytes = Math.Min(bestBytes, bytes);
        }
        output.WriteLine($"FST m32+Elapse x1M: {bestTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F1} ms, {bestBytes} B");
        Assert.Equal(0, bestBytes);
    }

    [Fact]
    public void ExecuteAndElapse_ShouldNotAllocate()
    {
        var host = new Host();
        var fpu = new Fpu8087(new Fpu8087State(), host, host);
        static void Run(Fpu8087 fpu, int count)
        {
            for (var i = 0; i < count; i++)
            {
                fpu.Execute(0xDB, 0xE2, default); // FNCLEX
                fpu.Elapse(3);
            }
        }

        Run(fpu, 20_000);
        var bestTicks = long.MaxValue;
        var bestBytes = long.MaxValue;
        for (var pass = 0; pass < 5; pass++)
        {
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var ticks = System.Diagnostics.Stopwatch.GetTimestamp();
            Run(fpu, 1_000_000);
            ticks = System.Diagnostics.Stopwatch.GetTimestamp() - ticks;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            bestTicks = Math.Min(bestTicks, ticks);
            bestBytes = Math.Min(bestBytes, bytes);
        }
        output.WriteLine($"FNCLEX+Elapse x1M: {bestTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F1} ms, {bestBytes} B");
        Assert.Equal(0, bestBytes);
    }
}
