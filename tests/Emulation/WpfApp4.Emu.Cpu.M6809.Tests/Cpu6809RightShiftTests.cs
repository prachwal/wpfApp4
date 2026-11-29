using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.M6809.Tests;

/// <summary>Przesunięcia w prawo nie są objęte wektorami, a na MC6809 (inaczej niż na 6800) nie zmieniają flagi V.</summary>
public sealed class Cpu6809RightShiftTests
{
    private const byte V = 0x02;

    [Theory]
    [InlineData(0x44, 0x01, 0x00)] // LSRA
    [InlineData(0x47, 0x81, 0xC0)] // ASRA
    [InlineData(0x46, 0x01, 0x00)] // RORA
    public void RightShift_LeavesOverflowAsItWas(byte opcode, byte input, byte result)
    {
        foreach (byte before in new byte[] { 0x00, V })
        {
            var bus = new Ram();
            bus.Memory[0xFFFE] = 0x10;
            bus.Memory[0x1000] = opcode;
            var cpu = new Cpu6809(bus);
            cpu.SetRegister("A", input);
            cpu.SetRegister("CC", before);

            cpu.Step();

            Assert.Equal(result, (byte)cpu.GetRegister("A"));
            Assert.Equal(before, (byte)(cpu.GetRegister("CC") & V));
            Assert.Equal(1, cpu.GetRegister("CC") & 1); // the bit shifted out goes to C
        }
    }

    private sealed class Ram : IBus
    {
        public byte[] Memory { get; } = new byte[0x10000];
        public byte Read(uint address) => Memory[(ushort)address];
        public void Write(uint address, byte value) => Memory[(ushort)address] = value;
    }
}
