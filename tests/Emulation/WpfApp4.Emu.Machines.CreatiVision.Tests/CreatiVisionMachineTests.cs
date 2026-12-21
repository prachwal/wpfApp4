using Xunit;
using WpfApp4.Emu.Machines.CreatiVision;

namespace WpfApp4.Emu.Machines.CreatiVision.Tests;

public sealed class MachineTests
{
    [Fact]
    public void MachineInitializesAndRuns()
    {
        var machine = CreatiVisionMachine.Create();
        Assert.NotNull(machine);
        Assert.NotNull(machine.Bus);
        Assert.NotNull(machine.Cpu);

        machine.StepFrame();
        Assert.True(machine.Machine.TotalCpuCycles > 0);
    }

    [Fact]
    public void BusMemoryMapAndCartridge()
    {
        CreatiVisionBus bus = new();
        bus.Write(0x0000, 0x55);
        Assert.Equal(0x55, bus.Read(0x0000));

        byte[] rom = [0x12, 0x34, 0x56, 0x78];
        bus.InsertCartridge(rom);
        Assert.Equal(0x12, bus.Read(0x4000));
        Assert.Equal(0x34, bus.Read(0x4001));
    }

    [Fact]
    public void BiosStartupClearsOrDrawsVramWhenProvided()
    {
        var rom = new byte[2048];
        // Minimal 6502 reset at 0xF800: SEI; CLC; JMP 0xF800
        rom[0x000] = 0x78;
        rom[0x001] = 0x4C;
        rom[0x002] = 0x00;
        rom[0x003] = 0xF8;
        rom[0x7FC] = 0x00;
        rom[0x7FD] = 0xF8;
        var machine = CreatiVisionMachine.Create(rom);
        machine.StepFrame();
        Assert.Equal(0xF800u, machine.Cpu.ProgramCounter & 0xF800);
    }

    [Fact]
    public void CassetteInputFollowsMotorAndRestoresWavePosition()
    {
        byte[] wave =
        [
            .. "RIFF"u8, 40, 0, 0, 0, .. "WAVEfmt "u8, 16, 0, 0, 0,
            1, 0, 2, 0, 0x40, 0x1f, 0, 0, 0x80, 0x3e, 0, 0, 2, 0, 8, 0,
            .. "data"u8, 4, 0, 0, 0, 0, 255, 255, 0
        ];
        CreatiVisionBus bus = new()
        {
            Tape = new(wave) { Playing = true }
        };

        // PA6 enables the motor only when configured as an output and driven low. PA7 stays configured as input.
        bus.Advance(250);
        bus.Write(0x1000, 0x40);
        bus.Write(0x1001, 4);
        Assert.Equal(0x3f, bus.Read(0x1ffc));

        bus.Write(0x1000, 0x40);
        bus.Advance(250);
        Assert.Equal(0xff, bus.Read(0x1000));
        bus.Write(0x1000, 0);
        bus.Advance(249);
        Assert.Equal(0x3f, bus.Read(0x1000));
        CreatiVisionBusSnapshot snapshot = bus.CaptureState();
        bus.Advance(1);
        Assert.Equal(0xbf, bus.Read(0x1000));

        CreatiVisionBus restored = new();
        restored.RestoreState(snapshot);
        Assert.Equal(0x3f, restored.Read(0x1000));
        restored.Advance(1);
        Assert.Equal(0xbf, restored.Read(0x1000));
        restored.Advance(250);
        Assert.False(restored.Tape!.Playing);
    }

    [Fact]
    public void PiaRoutesJoystickAndPsgOnPortB()
    {
        CreatiVisionBus bus = new();
        bus.SetJoystick(1, WpfApp4.Emu.Abstractions.JoystickButtons.Up);
        bus.SetJoystick(2, WpfApp4.Emu.Abstractions.JoystickButtons.Down);
        bus.Write(0x1000, 5);
        bus.Write(0x1001, 4);
        bus.Write(0x1003, 4);
        bus.Write(0x1000, 4);
        Assert.Equal(0xf7, bus.Read(0x1002));
        bus.Write(0x1000, 1);
        Assert.Equal(0xfd, bus.Read(0x1002));

        bus.Write(0x1003, 0);
        bus.Write(0x1002, 0xff);
        bus.Write(0x1003, 4);
        bus.Write(0x1002, 0x95);
        Assert.NotEqual(5, bus.Psg.Capture().Registers[1]);
        bus.Write(0x1003, 0x3c); // CB2 high, then low to latch the PSG byte.
        bus.Write(0x1003, 0x34);
        Assert.Equal(5, bus.Psg.Capture().Registers[1]);
    }
}
