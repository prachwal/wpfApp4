using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

public sealed class Cpu80286EffectiveAddressTimingTests
{
    [Theory]
    [InlineData(false, 0x07, 0, 5)] // MOV AX,[BX]
    [InlineData(false, 0x04, 0, 5)] // MOV AX,[SI]
    [InlineData(false, 0x00, 0, 5)] // MOV AX,[BX+SI]
    [InlineData(false, 0x40, 1, 6)] // MOV AX,[BX+SI+disp8]
    [InlineData(false, 0x80, 2, 6)] // MOV AX,[BX+SI+disp16]
    [InlineData(false, 0x47, 1, 5)] // MOV AX,[BX+disp8]
    [InlineData(false, 0x06, 2, 5)] // MOV AX,[disp16]
    [InlineData(true, 0x07, 0, 6)]
    [InlineData(true, 0x40, 1, 7)]
    public void MovFromMemory_Uses286AddressCalculationTiming(bool wait, byte modrm, int displacementBytes, int cycles)
    {
        var bus = new TestBus();
        bus.Memory[0x100] = 0x8B;
        bus.Memory[0x101] = modrm;
        if (displacementBytes > 0) bus.Memory[0x102] = 2;
        if (displacementBytes > 1) bus.Memory[0x103] = 0;
        var cpu = new Cpu80286(bus, bus, true, wait ? static _ => true : null);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 0x100);
        cpu.SetRegister("IP", 0x100);
        cpu.Step();
        Assert.Equal(cycles, cpu.LastStepCycles);
    }

    [Theory]
    [InlineData(0x07, 0, 5)]
    [InlineData(0x00, 0, 5)]
    [InlineData(0x40, 1, 6)]
    [InlineData(0x47, 1, 5)]
    public void FastMovFromMemory_ChargesOnlyBaseIndexDisplacement(int modrm, int displacementBytes, int cycles)
    {
        var bus = new TestBus();
        bus.Memory[0x100] = 0x8B;
        bus.Memory[0x101] = (byte)modrm;
        if (displacementBytes != 0) bus.Memory[0x102] = 2;
        var cpu = new Cpu80286(bus, bus);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("SI", 0x300);
        cpu.SetRegister("IP", 0x100);
        cpu.Step();
        Assert.Equal(cycles, cpu.LastStepCycles);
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
