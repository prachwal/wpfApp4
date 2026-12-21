using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Einstein;
using Xunit;

namespace WpfApp4.Emu.Machines.Einstein.Tests;

public sealed class EinsteinPrinter256Tests
{
    [Fact]
    public void DirectPortsLatchNibblesAndExposeBusyAndAck()
    {
        EinsteinBus bus = new(extended256k: true) { PrinterReady = () => true };
        List<byte> output = [];
        bus.PrinterByte += output.Add;
        bus.Out(0x32, 0x04);
        bus.Out(0x30, 0x11);
        Assert.Equal(0x40, bus.In(0x32) & 0x60);
        bus.Out(0x30, 0x01);
        Assert.Equal(0x60, bus.In(0x32) & 0x60);
        Assert.NotEqual(0, bus.In(0x20) & 4);
        bus.Advance(39);
        Assert.Empty(output);
        bus.Advance(1);
        Assert.Equal((byte)0x41, Assert.Single(output));
        Assert.Equal(0x20, bus.In(0x32) & 0x60);
        bus.Out(0x30, 0x01);
        bus.Advance(28);
        Assert.Equal(0, bus.In(0x32) & 0x60);
        bus.Advance(20);
        Assert.Equal(0x40, bus.In(0x32) & 0x60);
        Assert.Single(output);
    }

    [Fact]
    public void PendingTransferSurvivesSnapshotAndOfflineDoesNotPrint()
    {
        bool ready = true;
        EinsteinBus bus = new(extended256k: true) { PrinterReady = () => ready };
        List<byte> output = [];
        bus.PrinterByte += output.Add;
        bus.Out(0x32, 0x0a);
        bus.Out(0x30, 0x16);
        bus.Out(0x30, 0x06);
        bus.Advance(12);
        var state = bus.CaptureState();
        bus.Advance(100);
        bus.RestoreState(state);
        bus.Advance(28);
        Assert.Equal(2, output.Count);
        Assert.All(output, value => Assert.Equal((byte)0xa6, value));
        bus.Advance(100);
        ready = false;
        bus.Out(0x30, 0x16);
        bus.Out(0x30, 0x06);
        bus.Advance(100);
        Assert.Equal(2, output.Count);
        Assert.NotEqual(0, bus.In(0x32) & 0x20);
    }

    [Fact]
    public void JoystickInputsShareTheDirectPorts()
    {
        EinsteinBus bus = new(extended256k: true) { PrinterReady = () => true };
        bus.SetJoystick(1, JoystickButtons.Up | JoystickButtons.Fire);
        bus.SetJoystick(2, JoystickButtons.Right);
        Assert.Equal(0x0e, bus.In(0x30) & 0x1f);
        Assert.Equal(0x17, bus.In(0x32) & 0x1f);
        Assert.Equal(2, bus.In(0x20) & 3);
        Assert.Equal(0xff, bus.In(0x31));
    }

    [Fact]
    public void CpuPrintsThroughDirectPorts()
    {
        byte[] rom = new byte[EinsteinBus.RomSize];
        byte[] program = [0xf3, 0x3e, 0x04, 0xd3, 0x32, 0x3e, 0x11, 0xd3, 0x30,
            0x3e, 0x01, 0xd3, 0x30, 0xdb, 0x32, 0xe6, 0x20, 0x20, 0xfa, 0x76];
        program.CopyTo(rom, 0);
        EinsteinMachine machine = EinsteinMachine.Create(rom, profile: EinsteinMachine.ProfileEinstein256);
        List<byte> output = [];
        machine.Bus.PrinterReady = () => true;
        machine.Bus.PrinterByte += output.Add;
        for (int i = 0; i < 10 && !machine.Cpu.Halted; i++) machine.StepFrame();
        Assert.True(machine.Cpu.Halted);
        Assert.Equal((byte)0x41, Assert.Single(output));
    }
}
