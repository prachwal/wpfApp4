using WpfApp4.Emu.Abstractions;
using Xunit;

namespace WpfApp4.Emu.Machines.Atari5200.Tests;

public sealed class Atari5200MachineTests
{
    [Fact]
    public void RamAndRegisterMapping_BehavesAsExpected()
    {
        var built = Atari5200Machine.Create();
        var bus = (Atari5200Bus)built.Devices["bus"];

        // RAM ($0000-$3FFF)
        bus.Write(0x1234, 0xAB);
        Assert.Equal(0xAB, bus.Read(0x1234));

        // GTIA mapping ($C000-$CFFF): $C014 PAL register returns $0F for NTSC, $C010 TRIG0 is 1 when unpressed
        Assert.Equal(0x0F, bus.Read(0xC014));
        Assert.Equal(0x01, bus.Read(0xC010));

        // ANTIC mapping ($D400-$D4FF): $D40F NMIST lower 5 bits read as 1
        Assert.Equal(0x1F, bus.Read(0xD40F) & 0x1F);

        // POKEY mapping ($E800-$EFFF): $E80F SKSTAT defaults to $FF
        Assert.Equal(0xFF, bus.Read(0xE80F));
    }

    [Fact]
    public void CartridgeMirroring_WorksCorrectly()
    {
        var built = Atari5200Machine.Create();
        var bus = (Atari5200Bus)built.Devices["bus"];

        var rom16 = new byte[16384];
        rom16[0] = 0x12;
        rom16[16383] = 0x34;

        bus.InsertCartridge(rom16);

        // Cartridge mapped at $4000-$BFFF (32 KiB)
        Assert.Equal(0x12, bus.Read(0x4000));
        Assert.Equal(0x34, bus.Read(0x7FFF));
        // Mirrored in upper half
        Assert.Equal(0x12, bus.Read(0x8000));
        Assert.Equal(0x34, bus.Read(0xBFFF));

        bus.EjectCartridge();
        Assert.Equal(0xFF, bus.Read(0x4000));
    }

    [Fact]
    public void JoystickAnalogValues_AndTrigger_UpdateCorrectly()
    {
        var built = Atari5200Machine.Create();
        var bus = (Atari5200Bus)built.Devices["bus"];

        // Enable POKEY normal mode + slow pot scan (SKCTL bits 0-1)
        bus.Write(0xE80F, 0x03);

        // Default POT0/1 centered at 114
        bus.Write(0xE80B, 0x00); // POTGO
        bus.Advance(Atari5200Bus.CyclesPerLine * 240);
        Assert.Equal(114, bus.Read(0xE800));
        Assert.Equal(114, bus.Read(0xE801));
        Assert.Equal(0x01, bus.Read(0xC010));

        // Set left + up + fire on port 1 -> POT0=16, POT1=16, TRIG0=0
        bus.SetJoystick(1, JoystickButtons.Left | JoystickButtons.Up | JoystickButtons.Fire);
        bus.Write(0xE80B, 0x00);
        bus.Advance(Atari5200Bus.CyclesPerLine * 240);
        Assert.Equal(16, bus.Read(0xE800));
        Assert.Equal(16, bus.Read(0xE801));
        Assert.Equal(0x00, bus.Read(0xC010));

        // Set right + down on port 1 -> POT0=228, POT1=228, TRIG0=1
        bus.SetJoystick(1, JoystickButtons.Right | JoystickButtons.Down);
        bus.Write(0xE80B, 0x00);
        bus.Advance(Atari5200Bus.CyclesPerLine * 240);
        Assert.Equal(228, bus.Read(0xE800));
        Assert.Equal(228, bus.Read(0xE801));
        Assert.Equal(0x01, bus.Read(0xC010));
    }

    [Fact]
    public void MachineStep_AdvancesFrame()
    {
        var built = Atari5200Machine.Create();
        built.Machine.Run(Atari5200Bus.CyclesPerFrame, CancellationToken.None);
        Assert.Equal(Atari5200Bus.CyclesPerFrame, built.Machine.TotalCpuCycles);
    }

    [Fact]
    public void CaptureAndRestore_RoundTripsState()
    {
        var built = Atari5200Machine.Create();
        var bus = (Atari5200Bus)built.Devices["bus"];

        bus.Write(0x0123, 0x5A);
        built.Machine.Run(120, CancellationToken.None);
        var cpuSnapshot = built.Machine.Cpu.Capture();
        var busSnapshot = bus.CaptureState();
        var expectedPc = built.Machine.Cpu.ProgramCounter;

        bus.Write(0x0123, 0x00);
        built.Machine.Run(120, CancellationToken.None);

        bus.RestoreState(busSnapshot);
        built.Machine.Cpu.Restore(cpuSnapshot);

        Assert.Equal(0x5A, bus.Read(0x0123));
        Assert.Equal(expectedPc, built.Machine.Cpu.ProgramCounter);
    }

    [Fact]
    public void AllFourControllerPorts_MapToPokeyPotsAndGtiaTriggers()
    {
        var built = Atari5200Machine.Create();
        var bus = (Atari5200Bus)built.Devices["bus"];

        Assert.Equal(4, bus.JoystickPorts);
        Assert.Throws<ArgumentOutOfRangeException>(() => bus.SetJoystick(0, JoystickButtons.Fire));
        Assert.Throws<ArgumentOutOfRangeException>(() => bus.SetJoystick(5, JoystickButtons.Fire));

        bus.Write(0xE80F, 0x03);
        bus.SetJoystick(1, JoystickButtons.Left | JoystickButtons.Fire);
        bus.SetJoystick(2, JoystickButtons.Right | JoystickButtons.Up);
        bus.SetJoystick(3, JoystickButtons.Down | JoystickButtons.Fire);
        bus.SetJoystick(4, JoystickButtons.Right | JoystickButtons.Down);

        bus.Write(0xE80B, 0x00); // POTGO
        bus.Advance(Atari5200Bus.CyclesPerLine * 240);

        Assert.Equal(16, bus.Read(0xE800));
        Assert.Equal(114, bus.Read(0xE801));
        Assert.Equal(228, bus.Read(0xE802));
        Assert.Equal(16, bus.Read(0xE803));
        Assert.Equal(114, bus.Read(0xE804));
        Assert.Equal(228, bus.Read(0xE805));
        Assert.Equal(228, bus.Read(0xE806));
        Assert.Equal(228, bus.Read(0xE807));

        Assert.Equal(0x00, bus.Read(0xC010));
        Assert.Equal(0x01, bus.Read(0xC011));
        Assert.Equal(0x00, bus.Read(0xC012));
        Assert.Equal(0x01, bus.Read(0xC013));
    }
}
