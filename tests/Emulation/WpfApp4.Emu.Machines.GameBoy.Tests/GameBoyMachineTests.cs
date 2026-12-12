using WpfApp4.Emu.Machines.GameBoy;

namespace WpfApp4.Emu.Tests.Machines.GameBoy;

public sealed class GameBoyMachineTests
{
    [Fact]
    public void CpuExecutesCartridgeProgramAndTicksMachineDevices()
    {
        var rom = CreateRom();
        rom[0x100] = 0x3E; // LD A,$55
        rom[0x101] = 0x55;
        rom[0x102] = 0xEA; // LD ($C000),A
        rom[0x103] = 0x00;
        rom[0x104] = 0xC0;
        var machine = new GameBoyMachine(rom);

        Assert.Equal(8, machine.StepInstruction().Cycles);
        Assert.Equal(16, machine.StepInstruction().Cycles);
        Assert.Equal(0x55, machine.Bus.Read(0xC000));
        Assert.Equal(0x55, machine.Bus.Read(0xE000));
        Assert.Equal(24, machine.TotalTCycles);
    }

    [Fact]
    public void OamDmaCopies160BytesAndBlocksCpuBusUntilComplete()
    {
        var machine = new GameBoyMachine(CreateRom());
        machine.Bus.Write(0xFF40, 0); // LCD off, so OAM is readable afterwards
        for (var i = 0; i < 160; i++) machine.Bus.Write((ushort)(0xC000 + i), (byte)i);
        machine.Bus.Write(0xFF46, 0xC0);
        Assert.Equal(0xFF, machine.Bus.Read(0xC000));
        for (var i = 0; i < 164 * 4; i++) machine.Bus.TickTCycle();
        Assert.False(machine.Bus.DmaActive);
        Assert.Equal(0, machine.Bus.Read(0xFE00));
        Assert.Equal(159, machine.Bus.Read(0xFE9F));
        Assert.Equal(0, machine.Bus.Read(0xC000));
    }

    [Fact]
    public void OamDmaFromVramLeavesRomWramAndIoReadable()
    {
        var rom = CreateRom();
        rom[0x200] = 0x5A;
        var machine = new GameBoyMachine(rom);
        machine.Bus.Write(0xC000, 0x42);
        machine.Bus.Write(0xFF46, 0x80);

        Assert.Equal(0x5A, machine.Bus.Read(0x0200));
        Assert.Equal(0x42, machine.Bus.Read(0xC000));
        Assert.Equal(0xFC, machine.Bus.Read(0xFF47));
        Assert.Equal(0xFF, machine.Bus.Read(0x8000));
        Assert.Equal(0xFF, machine.Bus.Read(0xFE00));
    }

    [Fact]
    public void ResetLeavesTheStateTheDmgBootRomHandsOver()
    {
        var machine = new GameBoyMachine(CreateRom());
        machine.Bus.Write(0xFF40, 0);
        machine.Reset();

        Assert.Equal(0x91, machine.Bus.Read(0xFF40));
        Assert.Equal(0xFC, machine.Bus.Read(0xFF47));
        Assert.Equal(0xAB, machine.Bus.Read(0xFF04));
        Assert.Equal(0xE1, machine.Bus.Read(0xFF0F));
        Assert.Equal(0x77, machine.Bus.Read(0xFF24));
        Assert.Equal(0xF3, machine.Bus.Read(0xFF25));
        Assert.Equal(0x80, machine.Bus.Read(0xFF26) & 0x80);
    }

    [Fact]
    public void SnapshotRestoresCpuMemoryAndFrameState()
    {
        var machine = new GameBoyMachine(CreateRom());
        machine.Bus.Write(0xC123, 0xA7);
        machine.StepInstruction();
        var state = machine.Capture();
        machine.Bus.Write(0xC123, 0x11);
        machine.Restore(state);

        Assert.Equal(0xA7, machine.Bus.Read(0xC123));
        Assert.Equal(0x0101u, machine.Cpu.ProgramCounter);
        Assert.Equal(state.TotalTCycles, machine.TotalTCycles);
    }

    [Fact]
    public void RunFrame_AdvancesToNextPpuFrame()
    {
        var rom = CreateRom();
        rom[0x100] = 0xC3; // JP $0100
        rom[0x101] = 0x00;
        rom[0x102] = 0x01;
        var machine = new GameBoyMachine(rom);
        machine.Bus.Write(0xFF40, 0x91);

        var cycles = machine.RunFrame();

        Assert.Equal(1, machine.Bus.FrameNumber);
        Assert.InRange(cycles, 70_000, 70_500);
        Assert.Equal(cycles, machine.Bus.TotalTCycles);
    }

    private static byte[] CreateRom()
    {
        var rom = new byte[0x8000];
        rom[0x147] = 0;
        rom[0x148] = 0;
        rom[0x149] = 0;
        return rom;
    }
}
