using System.Diagnostics;
using WpfApp4.Emu.Cpu.M68000;
using Xunit.Abstractions;
using WpfApp4.Emu.Machines.MegaDrive;

namespace WpfApp4.Emu.Machines.MegaDrive.Tests;

public sealed class MegaDriveMachineTests(ITestOutputHelper output)
{
    [Fact]
    public void CaptureRestorePreservesCpuAndClockedDeviceState()
    {
        MegaDriveMachine machine = MegaDriveMachine.Create(MegaDriveProfile.All[0], CreateRom());
        machine.Machine.Run(200, CancellationToken.None);
        MegaDriveMachineSnapshot saved = machine.Capture();
        machine.Machine.Run(100, CancellationToken.None);

        machine.Restore(saved);
        Assert.Equal(saved.MainCpu.State, machine.Machine.Cpu.Capture().State);
        Assert.Equal(saved.Z80Phase, machine.Clock.Z80Phase);
        Assert.Equal(saved.Vdp.LinePhase, machine.Bus.Vdp.LinePhase);
        Assert.Equal(saved.Psg.SamplePhase, machine.Bus.Psg.Capture().SamplePhase);
        Assert.Equal(saved.Psg.Ring, machine.Bus.Psg.Capture().Ring);
    }

    [Fact]
    public void Ym2612KeepsBothRegisterBanksAndKeyStateInSnapshot()
    {
        var ym = new Ym2612();
        ym.WriteAddress(0, 0x30); ym.WriteData(0, 0x11);
        ym.WriteAddress(1, 0x30); ym.WriteData(1, 0x22);
        ym.WriteAddress(0, 0x28); ym.WriteData(0, 0xF0);
        Ym2612Snapshot saved = ym.Capture();

        Assert.Equal((byte)0x11, saved.Registers[0][0x30]);
        Assert.Equal((byte)0x22, saved.Registers[1][0x30]);
        Assert.True(saved.KeyOn.Take(4).All(static key => key));
        ym.Reset(); ym.Restore(saved);
        Assert.Equal(saved.Registers[0], ym.Capture().Registers[0]);
        Assert.Equal(saved.KeyOn, ym.Capture().KeyOn);
    }

    [Fact]
    public void MemoryToVdpDmaQueuesMainCpuStallCycles()
    {
        MegaDriveMachine machine = MegaDriveMachine.Create(MegaDriveProfile.All[0], CreateRom());
        MegaDriveVdp vdp = machine.Bus.Vdp;
        WriteRegister(vdp, 1, 0x50); WriteRegister(vdp, 15, 1); WriteRegister(vdp, 19, 3);
        WriteRegister(vdp, 20, 0); WriteRegister(vdp, 21, 0x80); WriteRegister(vdp, 22, 1); WriteRegister(vdp, 23, 0);
        vdp.WriteWord(4, 0x4000); vdp.WriteWord(4, 0x80); // VRAM write with DMA enabled

        machine.Clock.Advance(100);

        Assert.Equal(3, machine.Bus.TakeStallCycles(100));
        MegaDriveVdpSnapshot state = vdp.Capture();
        Assert.Equal((byte)0x10, state.Vram[0]);
        Assert.Equal((byte)0x12, state.Vram[1]);
        Assert.Equal((byte)0x14, state.Vram[2]);
        Assert.Equal((byte)0x15, state.Vram[3]);
    }

    [Fact]
    public void VblankPulsesZ80InterruptAndSnapshotKeepsRemainingPulse()
    {
        MegaDriveMachine machine = MegaDriveMachine.Create(MegaDriveProfile.All[0], CreateRom());
        ReleaseZ80(machine);
        for (int i = 0; i < 1_400 && !machine.Bus.Vdp.VerticalInterruptPending; i++)
            machine.Clock.Advance(100);

        Assert.True(machine.Bus.Vdp.VerticalInterruptPending);
        Assert.True(machine.Clock.Z80VblankIrqAsserted);
        MegaDriveMachineSnapshot snapshot = machine.Capture();
        Assert.InRange(snapshot.Z80VblankPulseRemaining, 1, 3420); // one H32/H40 line is 3,420 master ticks

        machine.Clock.Advance(1_000);
        Assert.False(machine.Clock.Z80VblankIrqAsserted);
    }

    [Fact]
    public void Z80VblankIrqTriggersIsrOnceAndClearsOnAcknowledge()
    {
        MegaDriveMachine machine = MegaDriveMachine.Create(MegaDriveProfile.All[0], CreateRom());
        // Z80 program at 0x0000:
        //   0000: 31 00 20  LD SP, $2000
        //   0003: ED 56     IM 1
        //   0005: FB        EI
        //   0006: 76        HALT
        //   0007: 18 FD     JR $0006
        // ISR at 0x0038:
        //   0038: 21 00 10  LD HL, $1000
        //   003B: 34        INC (HL)
        //   003C: FB        EI
        //   003D: ED 4D     RETI
        byte[] ram = machine.Z80Bus.Ram;
        byte[] main = [0x31, 0x00, 0x20, 0xED, 0x56, 0xFB, 0x76, 0x18, 0xFD];
        main.CopyTo(ram, 0x0000);
        byte[] isr = [0x21, 0x00, 0x10, 0x34, 0xFB, 0xED, 0x4D];
        isr.CopyTo(ram, 0x0038);

        ReleaseZ80(machine);
        // Advance one full NTSC frame (262 * 3420 / 7 ≈ 128,005 68k cycles)
        machine.Clock.Advance((long)MegaDriveProfile.All[0].LinesPerFrame * MegaDriveVdp.MasterCyclesPerLine / MegaDriveProfile.CpuClockDivisor + 1);

        Assert.Equal((byte)1, ram[0x1000]);
        Assert.False(machine.Clock.Z80VblankIrqAsserted);

        // Advance a second frame even without 68k clearing VDP V-Int status: Z80 gets the second VBlank IRQ too
        machine.Clock.Advance((long)MegaDriveProfile.All[0].LinesPerFrame * MegaDriveVdp.MasterCyclesPerLine / MegaDriveProfile.CpuClockDivisor + 1);

        Assert.Equal((byte)2, ram[0x1000]);
        Assert.False(machine.Clock.Z80VblankIrqAsserted);
    }

    [Fact]
    public void ReleaseClockBenchmarkRunsFivePassesWithoutAllocations()
    {
        MegaDriveMachine machine = MegaDriveMachine.Create(MegaDriveProfile.All[0], CreateRom());
        ReleaseZ80(machine);
        machine.Machine.Run(machine.Profile.CpuClockHz / 60 * 3, CancellationToken.None); // warm video/audio/Z80 paths across three frames
        machine.Reset();
        ReleaseZ80(machine);
        machine.Machine.Run(25_000, CancellationToken.None); // warm the reset + run path too
        machine.Reset();
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        long cpuAllocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 2500; i++) _ = cpu.Step();
        long cpuAllocated = GC.GetAllocatedBytesForCurrentThread() - cpuAllocatedBefore;
        Assert.Equal(0, cpuAllocated);
        output.WriteLine($"Direct 2,500 CPU steps allocate {cpuAllocated} B.");
        long bestTicks = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            machine.Reset();
            ReleaseZ80(machine);
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            machine.Machine.Run(25_000, CancellationToken.None);
            long elapsed = Stopwatch.GetTimestamp() - start;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            Assert.Equal(0, allocated);
            if (elapsed < bestTicks) bestTicks = elapsed;
        }
        Assert.True(bestTicks > 0);
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, bestTicks).TotalMilliseconds:F3} ms per 25,000 68k cycles; 0 B allocated.");
    }

    private static byte[] CreateRom()
    {
        byte[] image = new byte[0x8000];
        image[0] = 0x00; image[1] = 0xFF; image[2] = 0x00; image[3] = 0x00;
        image[4] = 0; image[5] = 0; image[6] = 2; image[7] = 0;
        image[0x200] = 0x60; image[0x201] = 0xFE;
        image[0x300] = 0x10; image[0x301] = 0x11; image[0x302] = 0x12;
        image[0x303] = 0x13; image[0x304] = 0x14; image[0x305] = 0x15;
        return image;
    }

    private static void WriteRegister(MegaDriveVdp vdp, byte register, byte value) =>
        vdp.WriteWord(4, (ushort)(0x8000 | (register << 8) | value));

    private static void ReleaseZ80(MegaDriveMachine machine) =>
        machine.Bus.WriteWordBigEndian(MegaDriveBus.ResetAddress, 0x0100, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData);
}
