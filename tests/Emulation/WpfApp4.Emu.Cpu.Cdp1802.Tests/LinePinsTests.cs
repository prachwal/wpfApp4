using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Line pin conventions and external flag branches.</summary>
public sealed class LinePinsTests
{
    [Fact]
    public void Ef_inputs_are_independent_and_default_to_inactive()
    {
        var pins = new LinePins();

        Assert.False(pins.Ef1);
        Assert.False(pins.Ef2);
        Assert.False(pins.Ef3);
        Assert.False(pins.Ef4);
        Assert.True(pins.MemoryEnable);

        pins.Ef2 = true;

        Assert.False(pins.Ef1);
        Assert.True(pins.Ef2);
        Assert.False(pins.Ef3);
        Assert.False(pins.Ef4);
    }

    [Theory]
    [InlineData((byte)0x34, true, 0x0210)]
    [InlineData((byte)0x34, false, 0x0202)]
    [InlineData((byte)0x3C, true, 0x0202)]
    [InlineData((byte)0x3C, false, 0x0210)]
    public void B1_and_bn1_use_the_asserted_convention(byte opcode, bool asserted, ushort expected)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, opcode);
        memory.Write(0x0201, 0x10);
        var pins = new LinePins { Ef1 = asserted };
        var cpu = new Cpu(memory, pins: pins);
        cpu.Step();
        cpu.State.P = 1;
        cpu.State.Registers[1] = 0x0200;

        cpu.Step();
        cpu.Step();

        Assert.Equal(expected, cpu.State.Registers[1]);
    }

    [Fact]
    public void Q_output_callback_can_change_pins_for_the_next_step()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x7B);
        memory.Write(1, 0x00);
        var pins = new LinePins();
        var sink = new PinChangingOutput(pins);
        var cpu = new Cpu(memory, pins: pins, qOutput: sink);
        cpu.Step();

        cpu.Step();
        var observable = cpu.Step();

        Assert.True(pins.Ef1);
        Assert.Equal(StepStatus.Executed, observable.Status);
    }

    private sealed class PinChangingOutput : IQOutput
    {
        private readonly LinePins pins;

        public PinChangingOutput(LinePins pins) => this.pins = pins;

        public void OnQChanged(bool value) => pins.Ef1 = value;
    }
}
