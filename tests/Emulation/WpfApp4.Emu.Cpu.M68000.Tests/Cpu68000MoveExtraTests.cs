using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Cpu.M68000.Tests;

public sealed class Cpu68000MoveExtraTests
{
    [Fact]
    public void LeaAndPea_UseControlEffectiveAddress()
    {
        var bus = new TestBus();
        bus.SetCode(0x41D0, 0x4850); // LEA (A0),A0; PEA (A0)
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("A0", 0x1234);
        cpu.SetRegister("A7", 0x800);

        cpu.Step();
        cpu.Step();

        Assert.Equal(0x1234L, cpu.GetRegister("A0"));
        Assert.Equal(0x7FCL, cpu.GetRegister("A7"));
        Assert.Equal(0x1234u, bus.ReadLong(0x7FC));
    }

    [Fact]
    public void MovemLongPredecrement_ReversesRegisterMaskAndStoresBigEndian()
    {
        var bus = new TestBus();
        bus.SetCode(0x48E7, 0xC000); // MOVEM.L D0-D1,-(A7), reverse mask
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("D0", 0x11223344);
        cpu.SetRegister("D1", 0x55667788);
        cpu.SetRegister("A7", 0x800);

        cpu.Step();

        Assert.Equal(0x7F8L, cpu.GetRegister("A7"));
        Assert.Equal(0x11223344u, bus.ReadLong(0x7F8));
        Assert.Equal(0x55667788u, bus.ReadLong(0x7FC));
    }

    [Fact]
    public void MovepLong_TransfersBytesAtEvenOffsets()
    {
        var bus = new TestBus();
        bus.SetCode(0x01C9, 0x0010); // MOVEP.L D0,($10,A1)
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("D0", 0x12345678);
        cpu.SetRegister("A1", 0x400);

        cpu.Step();

        Assert.Equal((byte)0x12, bus.Read(0x410));
        Assert.Equal((byte)0x34, bus.Read(0x412));
        Assert.Equal((byte)0x56, bus.Read(0x414));
        Assert.Equal((byte)0x78, bus.Read(0x416));
    }

    [Fact]
    public void ExgSwapsDataAndAddressRegisters()
    {
        var bus = new TestBus();
        bus.SetCode(0xC188); // EXG D0,A0
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("D0", 0x12345678);
        cpu.SetRegister("A0", 0x89ABCDEF);

        cpu.Step();

        Assert.Equal(0x89ABCDEFL, cpu.GetRegister("D0"));
        Assert.Equal(0x12345678L, cpu.GetRegister("A0"));
    }

    private sealed class TestBus : IBus
    {
        private readonly byte[] _memory = new byte[1 << 20];
        public byte Read(uint address) => _memory[address];
        public void Write(uint address, byte value) => _memory[address] = value;
        public void SetCode(params ushort[] words)
        {
            WriteLong(0, 0x800);
            WriteLong(4, 0x200);
            for (var i = 0; i < words.Length; i++) WriteWord(0x200u + (uint)(i * 2), words[i]);
        }
        public uint ReadLong(uint address) => (uint)Read(address) << 24 | (uint)Read(address + 1) << 16 | (uint)Read(address + 2) << 8 | Read(address + 3);
        private void WriteLong(uint address, uint value)
        {
            Write(address, (byte)(value >> 24)); Write(address + 1, (byte)(value >> 16));
            Write(address + 2, (byte)(value >> 8)); Write(address + 3, (byte)value);
        }
        private void WriteWord(uint address, ushort value) { Write(address, (byte)(value >> 8)); Write(address + 1, (byte)value); }
    }
}
