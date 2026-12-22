using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

public sealed class Cpu80286LoadAllTests
{
    private sealed class Ram : IBus, IPortBus
    {
        public readonly byte[] Memory = new byte[0x200000];
        public byte Read(uint address) => Memory[address & 0x1FFFFF];
        public void Write(uint address, byte value) => Memory[address & 0x1FFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    private static void Word(Ram ram, int offset, int value) { ram.Memory[0x800 + offset] = (byte)value; ram.Memory[0x801 + offset] = (byte)(value >> 8); }

    private static void Descriptor(Ram ram, int offset, long baseAddress, int access, int limit)
    {
        ram.Memory[0x800 + offset] = (byte)baseAddress; ram.Memory[0x801 + offset] = (byte)(baseAddress >> 8); ram.Memory[0x802 + offset] = (byte)(baseAddress >> 16);
        ram.Memory[0x803 + offset] = (byte)access; ram.Memory[0x804 + offset] = (byte)limit; ram.Memory[0x805 + offset] = (byte)(limit >> 8);
    }

    [Fact]
    public void LoadAll_ShouldLoadRegistersAndSegmentCaches_SoRealModeReachesAbove1MB()
    {
        // Tak robi HIMEM.SYS na 286: tabela pod 800h z bazą DS ponad 1 MB, potem zwykły rozkaz pamięci w trybie rzeczywistym.
        var ram = new Ram();
        new byte[] { 0xEA, 0x00, 0x05, 0x00, 0x00 }.CopyTo(ram.Memory, 0xFFFF0); // reset: JMP 0000:0500
        new byte[] { 0x0F, 0x05, 0xA1, 0x00, 0x00, 0xF4 }.CopyTo(ram.Memory, 0x500); // LOADALL ; MOV AX,[0] (słowo) ; HLT
        ram.Memory[0x100000] = 0x77; ram.Memory[0x100001] = 0x66;
        Word(ram, 0x06, 0xFFF0);   // MSW: tryb rzeczywisty
        Word(ram, 0x18, 0x0002);   // FLAGS
        Word(ram, 0x1A, 0x0502);   // IP -> MOV AL,[0]
        Word(ram, 0x1E, 0x0000);   // DS
        Word(ram, 0x22, 0x0000);   // CS
        Word(ram, 0x2E, 0x5678);   // BX
        Word(ram, 0x34, 0x1234);   // AX
        Descriptor(ram, 0x36, 0x000000, 0x93, 0xFFFF);  // ES
        Descriptor(ram, 0x3C, 0x000000, 0x9B, 0xFFFF);  // CS
        Descriptor(ram, 0x42, 0x000000, 0x93, 0xFFFF);  // SS
        Descriptor(ram, 0x48, 0x100000, 0x93, 0xFFFF);  // DS: baza 1 MB
        var cpu = new Cpu80286(ram, ram);

        for (var step = 0; step < 100 && !cpu.Halted; step++) cpu.Step();

        Assert.True(cpu.Halted);
        Assert.Equal(0x6677, cpu.Registers.First(r => r.Name == "AX").Value); // słowo z pamięci spod 100000h (baza DS z bufora, nie selektor<<4)
        Assert.Equal(0x5678, cpu.Registers.First(r => r.Name == "BX").Value);
    }

    [Fact]
    public void LoadAll_InProtectedModeCannotClearPe()
    {
        var ram = new Ram();
        ram.Memory[0x500] = 0x0F;
        ram.Memory[0x501] = 0x05;
        Word(ram, 0x06, 0); // attempted real-mode MSW
        Word(ram, 0x18, 2);
        Word(ram, 0x1A, 0x502);
        Descriptor(ram, 0x36, 0, 0x93, 0xFFFF);
        Descriptor(ram, 0x3C, 0, 0x9B, 0xFFFF);
        Descriptor(ram, 0x42, 0, 0x93, 0xFFFF);
        Descriptor(ram, 0x48, 0, 0x93, 0xFFFF);
        var cpu = new Cpu80286(ram, ram);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("IP", 0x500);
        cpu.SetRegister("MSW", 1);
        cpu.Step();
        Assert.Equal(1, cpu.GetRegister("MSW") & 1);
        Assert.Equal(0x502, cpu.GetRegister("IP"));
    }
}
