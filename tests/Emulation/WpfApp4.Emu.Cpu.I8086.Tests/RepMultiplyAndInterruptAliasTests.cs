using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class RepMultiplyAndInterruptAliasTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RepUnsignedMultiply_ShouldNegateProduct(bool eightBitBus, bool exact)
    {
        var ram = new Ram();
        // F2 MUL BL, then F3 MUL BX. Both prefixes set the internal sign latch.
        new byte[] { 0xF2, 0xF6, 0xE3, 0xF3, 0xF7, 0xE3 }.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: eightBitBus, exactTimingEnabled: exact);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("AX", 1);
        cpu.SetRegister("BX", 0x00FF);
        cpu.Jump(0x500);
        cpu.Step();
        Assert.Equal(0xFF01, cpu.GetRegister("AX"));
        Assert.Equal(0x0801, cpu.GetRegister("FLAGS") & 0x0801);

        cpu.SetRegister("AX", 1);
        cpu.SetRegister("BX", 0xFFFF);
        cpu.Step();
        Assert.Equal(1, cpu.GetRegister("AX"));
        Assert.Equal(0xFFFF, cpu.GetRegister("DX"));
        Assert.Equal(0x0801, cpu.GetRegister("FLAGS") & 0x0801);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void Interrupt_ShouldReadVectorBeforeStackOverwritesIt(bool eightBitBus, bool exact, bool software)
    {
        var ram = new Ram();
        ram.Memory[0] = 0x34; ram.Memory[1] = 0x12;
        ram.Memory[2] = 0x78; ram.Memory[3] = 0x56;
        byte[] code = software ? [0xCD, 0x00] : [0xF7, 0xFE]; // INT 0 or IDIV SI with SI=0
        code.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram, is8088: eightBitBus, exactTimingEnabled: exact);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0xFFFF);
        cpu.SetRegister("SP", 0x11); // FLAGS push crosses the 20-bit boundary into vector 0.
        cpu.SetRegister("SI", 0);
        cpu.Jump(0x500);

        cpu.Step();

        Assert.Equal(0x1234, cpu.GetRegister("IP"));
        Assert.Equal(0x5678, cpu.GetRegister("CS"));
        Assert.Equal(0x0B, cpu.GetRegister("SP"));
    }

    private sealed class Ram : IBus, IPortBus
    {
        public byte[] Memory { get; } = new byte[0x100000];
        public byte Read(uint address) => Memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
