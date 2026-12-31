using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.M68000.Tests;

public sealed class Cpu68000PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void NopLoopHasZeroAllocationBestOfFive()
    {
        var bus = new NopBus();
        var cpu = new Cpu68000(bus);
        for (var i = 0; i < 10_000; i++) cpu.Step();

        long bestTicks = long.MaxValue;
        long allocated = 0;
        for (var sample = 0; sample < 5; sample++)
        {
            cpu.Reset();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var instruction = 0; instruction < 25_000; instruction++) cpu.Step();
            var elapsed = Stopwatch.GetTimestamp() - start;
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (elapsed < bestTicks) bestTicks = elapsed;
        }

        var elapsedMs = bestTicks * 1000d / Stopwatch.Frequency;
        output.WriteLine($"Best of 5: {elapsedMs:F3} ms / 25,000 NOP; allocated {allocated} B.");
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void MixedLoopStepBatchHasZeroAllocationBestOfFive()
    {
        var bus = new NopBus();
        // 0x0200: MOVEQ #1,D1; MOVEQ #100,D0; ADD.L D1,D2; DBRA D0,-4; BRA.S -10
        ushort[] code = [0x7201, 0x7064, 0xD481, 0x51C8, 0xFFFC, 0x60F4];
        for (var i = 0; i < code.Length; i++)
            bus.WriteWordBigEndian((uint)(0x0200 + i * 2), code[i], M68kFunctionCode.SupervisorData);

        var cpu = new Cpu68000(bus);
        cpu.StepBatch(100_000, out _);

        long bestTicks = long.MaxValue;
        long bestAlloc = long.MaxValue;
        for (var sample = 0; sample < 5; sample++)
        {
            cpu.Reset();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            cpu.StepBatch(2_000_000, out _);
            var elapsed = Stopwatch.GetTimestamp() - start;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (elapsed < bestTicks) bestTicks = elapsed;
            if (allocated < bestAlloc) bestAlloc = allocated;
        }

        var elapsedMs = bestTicks * 1000d / Stopwatch.Frequency;
        output.WriteLine($"Mixed StepBatch best of 5: {elapsedMs:F3} ms / 2,000,000 cycles ({2_000_000 / (elapsedMs / 1000d) / 1e6:F2} M cyc/s); allocated {bestAlloc} B.");
        Assert.Equal(0, bestAlloc);
    }

    private sealed class NopBus : IM68kBus
    {
        private readonly byte[] _memory = new byte[1 << 20];

        public NopBus()
        {
            Array.Fill(_memory, (byte)0x4E);
            for (var address = 1; address < _memory.Length; address += 2) _memory[address] = 0x71;
            WriteLong(0, 0x0000_8000);
            WriteLong(4, 0x0000_0200);
        }

        public byte Read(uint address) => _memory[address];
        public void Write(uint address, byte value) => _memory[address] = value;
        public byte ReadByte(uint address, M68kFunctionCode functionCode) => _memory[address];
        public void WriteByte(uint address, byte value, M68kFunctionCode functionCode) => _memory[address] = value;
        public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode) => (ushort)((_memory[address] << 8) | _memory[address + 1]);
        public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
        { _memory[address] = (byte)(value >> 8); _memory[address + 1] = (byte)value; }
        private void WriteLong(uint address, uint value)
        {
            WriteWordBigEndian(address, (ushort)(value >> 16), M68kFunctionCode.SupervisorData);
            WriteWordBigEndian(address + 2, (ushort)value, M68kFunctionCode.SupervisorData);
        }
    }
}
