using System.Text.Json;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

public sealed class Cpu80286BusCycleTests
{
    [Theory]
    [InlineData(0xA1, "MEMR", false)]
    [InlineData(0xA1, "MEMR", true)]
    [InlineData(0xA3, "MEMW", false)]
    [InlineData(0xA3, "MEMW", true)]
    public void AlignedWordTransfer_UsesTwoClocksPlusWait(int opcode, string operation, bool wait)
    {
        var bus = new TestBus();
        bus.Memory[0x100] = (byte)opcode;
        bus.Memory[0x101] = 0x00;
        bus.Memory[0x102] = 0x02;
        var cpu = new Cpu80286(bus, bus, true, address => wait && address == 0x200);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("IP", 0x100);
        cpu.Step();
        var transfer = cpu.LastStepBusTrace.Where(line => line.Contains(":00200:", StringComparison.Ordinal))
            .Select(line => line.Split(':')[1] + ":" + line.Split(':')[2]).ToArray();
        Assert.Equal(wait ? new[] { operation + ":T1", "WAIT:Tw", operation + ":T2" }
                          : new[] { operation + ":T1", operation + ":T2" }, transfer);
    }

    [Fact]
    public void OddWordRead_DoesNotReadTheUnselectedLowLane()
    {
        var bus = new TestBus();
        bus.Memory[0x100] = 0xA1;
        bus.Memory[0x101] = 0x01;
        bus.Memory[0x102] = 0x02;
        var cpu = new Cpu80286(bus, bus, true);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("IP", 0x100);
        bus.Reads.Clear();
        cpu.Step();
        Assert.DoesNotContain(0x200u, bus.Reads);
        Assert.Contains(0x201u, bus.Reads);
        Assert.Contains(0x202u, bus.Reads);
    }

    [Fact]
    public void EmptyQueueFetchAtOddAddress_ReadsOnlyTheSelectedLane()
    {
        var bus = new TestBus();
        bus.Memory[0x101] = 0x90;
        var cpu = new Cpu80286(bus, bus, true);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("IP", 0x101);
        cpu.LoadPrefetchQueue([]);
        bus.Reads.Clear();
        cpu.Step();
        Assert.DoesNotContain(0x100u, bus.Reads);
        Assert.Contains(0x101u, bus.Reads);
        Assert.Contains(cpu.LastStepBusTrace, line => line.Contains(":CODE:T2:00101:", StringComparison.Ordinal));
    }

    [Fact]
    public void LegacySnapshot_WithSampledPrefetch_DoesNotReadTheBusAgain()
    {
        var bus = new TestBus();
        var cpu = new Cpu80286(bus, bus, true, static _ => true);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("IP", 0x100);
        cpu.LoadPrefetchQueue([]);
        for (var cycle = 0; cycle < 12 && cpu.PrefetchTransferPhase != 5; cycle++) cpu.AdvanceExactIdleCycles(1);
        Assert.Equal(5, cpu.PrefetchTransferPhase);
        var snapshot = cpu.Capture();
        var state = JsonNode.Parse(snapshot.State)!;
        state.AsObject().Remove("BusTimingVersion");
        state["PrefetchTransferLow"] = 0x90;
        state["PrefetchTransferHigh"] = 0x90;
        bus.Reads.Clear();
        cpu.Restore(snapshot with { State = JsonSerializer.SerializeToUtf8Bytes(state) });
        Assert.Empty(bus.Reads);
        var queue = cpu.CopyPrefetchQueue();
        Assert.Equal(2, queue.Length);
        Assert.Equal(0x90, queue[0]);
        Assert.Equal(0x90, queue[1]);
    }

    private sealed class TestBus : IBus, IPortBus
    {
        public byte[] Memory { get; } = new byte[1 << 20];
        public List<uint> Reads { get; } = [];
        public byte Read(uint address) { Reads.Add(address); return Memory[address]; }
        public void Write(uint address, byte value) => Memory[address] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
