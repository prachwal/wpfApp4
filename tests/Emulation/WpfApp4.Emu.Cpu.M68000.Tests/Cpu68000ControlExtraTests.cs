using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Cpu.M68000.Tests;

public sealed class Cpu68000ControlExtraTests
{
    [Fact]
    public void SwapAndExt_UpdateRegisterValuesAndFlags()
    {
        var bus = CreateBus(0x4840, 0x4881);
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("D0", 0x1234_5678);
        cpu.SetRegister("D1", 0xABCD_0080);

        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0x5678_1234L, cpu.GetRegister("D0"));
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0xABCD_FF80L, cpu.GetRegister("D1"));
        Assert.Equal(0x08L, cpu.GetRegister("CCR"));
    }

    [Fact]
    public void Dbcc_DecrementsLowWordAndBranchesWhileCounterIsNotMinusOne()
    {
        var bus = CreateBus(0x51C8, 0xFFFE, 0x4E71);
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("D0", 0x1234_0002);

        Assert.Equal(10, cpu.Step().Cycles);

        Assert.Equal(0x1234_0001L, cpu.GetRegister("D0"));
        Assert.Equal(0x200u, cpu.ProgramCounter);
    }

    [Fact]
    public void Scc_WritesTrueAsAllBitsSetToDataRegisterByte()
    {
        var bus = CreateBus(0x50C0);
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("D0", 0x1234_5678);

        Assert.Equal(6, cpu.Step().Cycles);

        Assert.Equal(0x1234_56FFL, cpu.GetRegister("D0"));
    }

    [Fact]
    public void Trap_UsesTrapVectorAndStacksException()
    {
        var bus = CreateBus(0x4E43);
        bus.WriteLong(35 * 4, 0x0000_0300);
        var cpu = new Cpu68000(bus);

        Assert.Equal(34, cpu.Step().Cycles);

        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x7FAL, cpu.GetRegister("SSP"));
    }

    [Fact]
    public void TraceMode_RaisesVector9AfterInstructionAndClearsTraceInHandler()
    {
        var bus = CreateBus(0x702A, 0x4E71); // MOVEQ #42,D0 ; NOP
        bus.WriteLong(9 * 4, 0x0000_0300);
        bus.WriteWord(0x300, 0x4E71); // NOP in trace handler
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("SR", 0x8000); // User mode, T=1

        Assert.Equal(38, cpu.Step().Cycles);

        Assert.Equal(42L, cpu.GetRegister("D0"));
        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x2000L, cpu.GetRegister("SR")); // T cleared, S=1
        Assert.Equal(0x7FAL, cpu.GetRegister("SSP"));
        Assert.Equal((ushort)0x8000, bus.ReadWord(0x7FA)); // Stacked SR has T=1
        Assert.Equal(0x0000_0202u, bus.ReadLong(0x7FC)); // Stacked PC is next instruction

        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0x302u, cpu.ProgramCounter);
    }

    [Fact]
    public void TraceMode_MoveToSrClearingTraceStillTracesOnce()
    {
        var bus = CreateBus(0x46FC, 0x2000, 0x4E71); // MOVE #$2000,SR ; NOP
        bus.WriteLong(9 * 4, 0x0000_0300);
        bus.WriteWord(0x300, 0x4E71); // NOP in trace handler
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("SR", 0xA700); // Supervisor mode, T=1, IPL=7

        Assert.Equal(50, cpu.Step().Cycles);

        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x2000L, cpu.GetRegister("SR"));
        Assert.Equal(0x7FAL, cpu.GetRegister("SSP"));
        Assert.Equal((ushort)0x2000, bus.ReadWord(0x7FA));
        Assert.Equal(0x0000_0204u, bus.ReadLong(0x7FC));

        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0x302u, cpu.ProgramCounter);
    }

    private static TestBus CreateBus(params ushort[] words)
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x0000_0800);
        bus.WriteLong(4, 0x0000_0200);
        for (var i = 0; i < words.Length; i++) bus.WriteWord(0x200 + (uint)(i * 2), words[i]);
        return bus;
    }

    private sealed class TestBus : IBus
    {
        private readonly byte[] _memory = new byte[1 << 20];
        public byte Read(uint address) => _memory[address];
        public void Write(uint address, byte value) => _memory[address] = value;
        public ushort ReadWord(uint address) => (ushort)((Read(address) << 8) | Read(address + 1));
        public uint ReadLong(uint address) => (uint)((ReadWord(address) << 16) | ReadWord(address + 2));
        public void WriteLong(uint address, uint value)
        {
            Write(address, (byte)(value >> 24)); Write(address + 1, (byte)(value >> 16));
            Write(address + 2, (byte)(value >> 8)); Write(address + 3, (byte)value);
        }
        public void WriteWord(uint address, ushort value) { Write(address, (byte)(value >> 8)); Write(address + 1, (byte)value); }
    }
}
