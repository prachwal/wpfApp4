using WpfApp4.Emu.Machines.Einstein;
using Xunit;

namespace WpfApp4.Emu.Machines.Einstein.Tests;

public sealed class EinsteinUserPortTests
{
    [Fact]
    public void CpuAcknowledgesHighestPriorityPioVector()
    {
        byte[] rom = new byte[EinsteinBus.RomSize];
        rom[0] = 0xfb; // EI
        rom[1] = 0x00; // NOP
        rom[2] = 0x76; // HALT
        rom[0xd0] = 0x00;
        rom[0xd1] = 0x02;
        rom[0xd2] = 0x00;
        rom[0xd3] = 0x03;
        rom[0x200] = 0x3e; rom[0x201] = 0x42; // LD A,42
        rom[0x202] = 0x32; rom[0x203] = 0x00; rom[0x204] = 0x90; // LD (9000),A
        rom[0x205] = 0x76;
        rom[0x300] = 0x3e; rom[0x301] = 0x99;
        rom[0x302] = 0x32; rom[0x303] = 0x00; rom[0x304] = 0x90;
        rom[0x305] = 0x76;
        EinsteinMachine machine = EinsteinMachine.Create(rom);
        machine.Cpu.SetInterruptMode(2);
        machine.Cpu.SetRegister("SP", 0x8000);
        EinsteinBus bus = machine.Bus;
        bus.Out(0x31, 0x4f); bus.Out(0x31, 0xd0); bus.Out(0x31, 0x87);
        bus.Out(0x33, 0x4f); bus.Out(0x33, 0xd2); bus.Out(0x33, 0x87);
        bus.Pio.SetStrobe(0, true); bus.Pio.SetStrobe(0, false);
        bus.StrobeUserPort();
        machine.StepFrame();
        Assert.Equal(0x42, bus.Read((ushort)0x9000));
        Assert.Equal((byte)0xd2, bus.Pio.PendingInterruptVector);
    }

    [Fact]
    public void InputStrobeRaisesProgrammedVectorAndAcknowledgementClearsIt()
    {
        EinsteinBus bus = new();
        List<byte> vectors = [];
        bus.SetInterruptVector = vectors.Add;
        bus.Out(0x33, 0x4f);
        bus.Out(0x33, 0xd2);
        bus.Out(0x33, 0x87);
        bus.SetUserPortInput(0x5a);
        Assert.False(bus.UserPortReady);
        bus.StrobeUserPort();
        Assert.Equal(0xd2, vectors[^1]);
        Assert.Equal(0x5a, bus.In(0x32));
        Assert.True(bus.UserPortReady);
        bus.AcknowledgeSerialInterrupt();
        Assert.Null(bus.Pio.PendingInterruptVector);
        var state = bus.CaptureState();
        bus.StrobeUserPort();
        bus.RestoreState(state);
        Assert.True(bus.UserPortReady);
        Assert.Null(bus.Pio.PendingInterruptVector);
    }

    [Fact]
    public void BitControlCombinesInputsAndOutputsAndMasksInterrupts()
    {
        EinsteinBus bus = new();
        bus.Out(0x33, 0xcf);
        bus.Out(0x33, 0xf0);
        bus.Out(0x32, 0x0c);
        bus.SetUserPortInput(0xa5);
        Assert.Equal(0xac, bus.In(0x32));
        Assert.Equal(0x0f, bus.UserPortOutputMask);
        bus.Out(0x33, 0xd4);
        bus.Out(0x33, 0xb7);
        bus.Out(0x33, 0xef); // monitor input bit 4, active high
        bus.SetUserPortInput(0x00);
        Assert.Null(bus.Pio.PendingInterruptVector);
        bus.SetUserPortInput(0x10);
        Assert.Equal((byte)0xd4, bus.Pio.PendingInterruptVector);
    }

    [Fact]
    public void ExtendedModelHasNoUserPort()
    {
        EinsteinBus bus = new(extended256k: true);
        Assert.False(bus.HasUserPort);
        bus.SetUserPortInput(0x00);
        bus.StrobeUserPort();
        Assert.Equal(0xff, bus.UserPortInput);
    }

    [Fact]
    public void UserPortInputAndOutputSurvivePrinterAccessAndRestore()
    {
        EinsteinBus bus = new();
        bus.Out(0x33, 0x4f); // Port B input mode
        bus.SetUserPortInput(0xa5);
        bus.StrobeUserPort();
        Assert.Equal(0xa5, bus.In(0x32));
        var state = bus.CaptureState();
        bus.SetUserPortInput(0x55);
        bus.RestoreState(state);
        Assert.Equal(0xa5, bus.In(0x32));
        List<byte> output = [];
        bus.UserPortOutput += output.Add;
        bus.Out(0x33, 0x0f); // Port B output mode
        bus.Out(0x32, 0x69);
        Assert.Equal(0x69, output[^1]);
    }
}
