using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Cpu.M68000.Tests;

public sealed class Cpu68000FoundationTests
{
    [Fact]
    public void ResetLoadsBigEndianStackAndProgramVectors()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x00001000);
        bus.WriteLong(4, 0x00000200);
        var cpu = new Cpu68000(bus);
        Assert.Equal(0x200u, cpu.ProgramCounter);
        Assert.Equal(0x1000L, cpu.GetRegister("SSP"));
        Assert.Equal(0x2700L, cpu.GetRegister("SR"));
    }

    [Fact]
    public void StepExecutesPrefetchedNopAndSnapshotRestoresState()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        bus.Memory[0x200] = 0x4E; bus.Memory[0x201] = 0x71;
        var cpu = new Cpu68000(bus);
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0x202u, cpu.ProgramCounter);
        var snapshot = cpu.Capture();
        cpu.SetRegister("D0", 123);
        cpu.Restore(snapshot);
        Assert.Equal(0, cpu.GetRegister("D0"));
        Assert.Equal(0x202u, cpu.ProgramCounter);
    }

    [Fact]
    public void MoveqAndMoveUpdateDataAndConditionCodes()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        bus.Memory[0x200] = 0x70; bus.Memory[0x201] = 0xFF; // MOVEQ #-1,D0
        bus.Memory[0x202] = 0x22; bus.Memory[0x203] = 0x00; // MOVE.L D0,D1
        var cpu = new Cpu68000(bus);

        cpu.Step(); cpu.Step();

        Assert.Equal(uint.MaxValue, cpu.GetRegister("D0"));
        Assert.Equal(uint.MaxValue, cpu.GetRegister("D1"));
        Assert.Equal(8L, cpu.GetRegister("CCR") & 8);
    }

    [Fact]
    public void BranchAndRtsFlushPrefetchQueue()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        bus.Memory[0x200] = 0x60; bus.Memory[0x201] = 0x02; // BRA.S $204
        bus.Memory[0x202] = 0x70; bus.Memory[0x203] = 0x11;
        bus.Memory[0x204] = 0x70; bus.Memory[0x205] = 0x22;
        var cpu = new Cpu68000(bus);

        cpu.Step(); cpu.Step();

        Assert.Equal(0x22L, cpu.GetRegister("D0"));
        Assert.Equal(0x206u, cpu.ProgramCounter);
    }

    [Fact]
    public void AddressErrorBuildsGroupZeroFrameAndKeepsSupervisorMode()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        bus.WriteLong(12, 0x300);
        var cpu = new Cpu68000(bus);

        cpu.RaiseAddressError(0x1235, true);

        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x0FF2L, cpu.GetRegister("SP"));
        Assert.Equal(0x2700L, cpu.GetRegister("SR"));
        Assert.Equal(0x0005, (bus.Memory[0x0FF2] << 8) | bus.Memory[0x0FF3]);
        Assert.Equal(0x00001235u, (uint)(bus.Memory[0x0FF4] << 24 | bus.Memory[0x0FF5] << 16 | bus.Memory[0x0FF6] << 8 | bus.Memory[0x0FF7]));
    }

    private sealed class TestBus : IBus
    {
        public readonly byte[] Memory = new byte[1 << 20];
        public byte Read(uint address) => Memory[address];
        public void Write(uint address, byte value) => Memory[address] = value;
        public void WriteLong(int address, uint value)
        {
            Memory[address] = (byte)(value >> 24); Memory[address + 1] = (byte)(value >> 16);
            Memory[address + 2] = (byte)(value >> 8); Memory[address + 3] = (byte)value;
        }
    }
}
