using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class BusBankSelectionTests
{
    [Fact]
    public void OddPrefetch_ReadsOnlyTheSelectedHighBank()
    {
        var bus = new RecordingBus();
        Array.Fill(bus.Memory, (byte)0x90);
        var cpu = new Cpu8086(bus, bus, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0);
        bus.Reads.Clear();

        cpu.Jump(0x501);

        Assert.Equal(0x501u, bus.Reads[0]);
        Assert.DoesNotContain(0x500u, bus.Reads);
    }

    [Fact]
    public void OddWord_ReadsHighThenLowBankWithoutReadingAdjacentBytes()
    {
        var bus = new RecordingBus();
        new byte[] { 0xA1, 0x01, 0x08 }.CopyTo(bus.Memory, 0x500); // MOV AX,[0801]
        bus.Memory[0x801] = 0x34;
        bus.Memory[0x802] = 0x12;
        var cpu = new Cpu8086(bus, bus, is8088: false, exactTimingEnabled: true);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.Jump(0x500);
        bus.Reads.Clear();

        cpu.Step();

        Assert.Equal(0x1234, cpu.GetRegister("AX"));
        Assert.DoesNotContain(0x800u, bus.Reads);
        Assert.Contains(0x801u, bus.Reads);
        Assert.Contains(0x802u, bus.Reads);
        var reads = cpu.LastStepBusStarts.Where(s => s.Status == "MEMR").ToArray();
        Assert.Collection(reads,
            first => { Assert.Equal(0x801u, first.Address); Assert.Equal(0, first.Bhe); },
            second => { Assert.Equal(0x802u, second.Address); Assert.Equal(1, second.Bhe); });
    }

    private sealed class RecordingBus : IBus, IPortBus
    {
        public byte[] Memory { get; } = new byte[0x100000];
        public List<uint> Reads { get; } = [];
        public byte Read(uint address) { Reads.Add(address); return Memory[address & 0xFFFFF]; }
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
