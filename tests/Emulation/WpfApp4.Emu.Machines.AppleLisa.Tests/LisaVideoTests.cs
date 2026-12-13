using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

public sealed class LisaVideoTests
{
    [Fact]
    public void PhysicalPageLatchUsesMsbFirstAndSetBitMeansBlack()
    {
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], new byte[0x4000]);
        machine.Bus.Ram[0x8000] = 0x80;
        machine.Bus.Mmu.SetSegment(0, 0, 0x54, 0x0900); // logical $4000 translates to the physical $E800 I/O register
        machine.Bus.WriteByte(0x4000, 1, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData);
        machine.RefreshFrame();
        Span<uint> frame = stackalloc uint[AppleLisaProfile.Width * AppleLisaProfile.Height];
        machine.Video.CopyTo(frame);
        Assert.Equal(0xFF000000u, frame[0]);
        Assert.Equal(0xFFFFFFFFu, frame[1]);
    }

    [Fact]
    public void OddLaneFloppyRamIsOneKiBAndEvenLaneDoesNotWrite()
    {
        AppleLisaBus bus = new(new byte[0x4000], 512 * 1024);
        bus.Mmu.SetSegment(0, 0, 0x40, 0x0900); // I/O space from physical $8000: the floppy RAM at $C000.
        bus.WriteByte(0x4000, 0x11, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData); // physical C000, ignored lane
        bus.WriteByte(0x4001, 0x5A, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData);
        Assert.Equal(0x5A, bus.FloppyRam[0]);
        Assert.Equal(0, bus.FloppyRam[1]);
    }

    [Fact]
    public void MachineSnapshotRestoresMmuRamVideoAndClockPhase()
    {
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], new byte[0x4000]);
        machine.Bus.Mmu.SetSegment(0, 1, 0x40, 0x0700);
        machine.Bus.Ram[12] = 0xA7;
        machine.Machine.Run(100, CancellationToken.None);
        AppleLisaMachineSnapshot saved = machine.Capture();
        machine.Bus.Ram[12] = 0;
        machine.Bus.Mmu.Reset();
        machine.Restore(saved);
        Assert.Equal(0xA7, machine.Bus.Ram[12]);
        Assert.Equal(new LisaSegment(0x40, 0x0700), machine.Bus.Mmu.GetSegment(0, 1));
        Assert.Equal(saved.Video.FramePhase, machine.Video.FramePhase);
    }
}
