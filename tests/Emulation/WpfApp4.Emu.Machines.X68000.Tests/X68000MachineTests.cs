using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000MachineTests
{
    [Fact]
    public void SyntheticIplStartsCpuFromOverlayAndSnapshotRestoresState()
    {
        byte[] ipl = new byte[X68000Profile.IplRomBytes];
        ipl[0x10000] = 0; ipl[0x10001] = 0x08; ipl[0x10002] = 0; ipl[0x10003] = 0; // SSP
        ipl[0x10004] = 0; ipl[0x10005] = 0; ipl[0x10006] = 1; ipl[0x10007] = 0; // PC $100
        ipl[0x10100] = 0x60; ipl[0x10101] = 0xFE; // BRA -2
        X68000Machine machine = X68000Machine.Create(X68000Profile.All[0], ipl, new byte[X68000Profile.CgRomBytes]);

        Assert.True(machine.Bus.IplOverlayEnabled);
        Assert.Equal(0x100u, machine.Machine.Cpu.ProgramCounter);
        machine.Machine.Run(100, CancellationToken.None);
        machine.Bus.WriteByte(0xE00000, 0x80, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData);
        X68000MachineSnapshot state = machine.Capture();
        machine.AdvanceFrame();
        machine.Reset();
        machine.Restore(state);

        Assert.Equal(state.Cpu.State, machine.Machine.Cpu.Capture().State);
        Assert.Equal(0x80, machine.Bus.Tvram[0]);
        Assert.Equal(state.FrameRateRemainder, machine.Capture().FrameRateRemainder);
    }
}
