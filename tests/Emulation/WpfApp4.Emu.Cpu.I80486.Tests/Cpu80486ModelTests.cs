using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486ModelTests
{
    [Fact]
    public void DefaultConstructor_ShouldKeep80386ModelAndResetState()
    {
        var cpu = new Cpu80386(new FlatBus(), new NullPorts());

        cpu.Model.Should().Be(Cpu80386Model.I80386DX);
        cpu.Name.Should().Be("Intel 80386");
        cpu.GetRegister("EDX").Should().Be(0x0300);
        cpu.GetRegister("CR0").Should().Be(0);
    }

    [Theory]
    [InlineData(Cpu80386Model.I80486SX, "Intel 80486SX", 0x0420, 0x00077FD5, 0x60000010)]
    [InlineData(Cpu80386Model.I80486DX, "Intel 80486DX", 0x0410, 0x00077FD5, 0x60000010)]
    [InlineData(Cpu80386Model.I80486DX2, "Intel 80486DX2", 0x0430, 0x00277FD5, 0x60000010)]
    public void Constructor_ShouldInitializeSelectedModel(Cpu80386Model model, string name, uint edx, uint flagsMask, uint cr0)
    {
        var cpu = new Cpu80386(new FlatBus(), new NullPorts(), model);

        cpu.Model.Should().Be(model);
        cpu.Name.Should().Be(name);
        cpu.GetRegister("EDX").Should().Be(edx);
        cpu.State.EflagsMask.Should().Be(flagsMask);
        cpu.GetRegister("CR0").Should().Be(cr0);
    }

    [Theory]
    [InlineData("TR3")]
    [InlineData("TR4")]
    [InlineData("TR5")]
    public void TestRegisters_ShouldBeAvailableToDebugger(string register)
    {
        var cpu = new Cpu80386(new FlatBus(), new NullPorts(), Cpu80386Model.I80486DX);

        cpu.SetRegister(register, 0x12345678);

        cpu.GetRegister(register).Should().Be(0x12345678);
        cpu.Registers.Should().Contain(entry => entry.Name == register && entry.Value == 0x12345678);
    }

    private sealed class FlatBus : IBus
    {
        private readonly byte[] _memory = new byte[0x100000];
        public byte Read(uint address) => _memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFFF] = value;
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
