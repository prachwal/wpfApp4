using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaMachineTests
{
    [Fact]
    public void Synthetic68000RomUsesOverlayThenClearsItThroughEffectiveCiaOutput()
    {
        byte[] rom = new byte[256 * 1024];
        rom[0] = 0x00; rom[1] = 0x07; rom[2] = 0xF0; rom[3] = 0x00; // SSP
        rom[4] = 0x00; rom[5] = 0x00; rom[6] = 0x01; rom[7] = 0x00; // PC
        byte[] program = [0x13, 0xFC, 0x00, 0x01, 0x00, 0xBF, 0xE2, 0x01,
                          0x13, 0xFC, 0x00, 0x00, 0x00, 0xBF, 0xE0, 0x01, 0x60, 0xFE];
        program.CopyTo(rom, 0x100);
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();
        machine.Machine.Run(120, CancellationToken.None);
        Assert.False(machine.Bus.OverlayEnabled);
        Assert.Equal(machine.Bus.ChipRam[0], machine.Bus.ReadByte(0, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void FrameClockAdvancesTodAndRestoresLineAndCpuState()
    {
        byte[] rom = new byte[256 * 1024];
        rom[0] = 0; rom[1] = 7; rom[2] = 0xF0; rom[3] = 0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom); machine.Reset();
        machine.Machine.Run(AmigaProfile.FrameCycles, CancellationToken.None);
        Assert.Equal(1, machine.Clock.TotalFrames);
        Assert.Equal(1u, machine.Bus.CiaA.Capture().Tod);
        AmigaMachineSnapshot snapshot = machine.Capture();
        machine.Machine.Run(1200, CancellationToken.None);
        machine.Restore(snapshot);
        Assert.Equal(snapshot.Line, machine.Clock.Line);
        Assert.Equal(snapshot.Cpu.State, machine.Machine.Cpu.Capture().State);
    }
}
