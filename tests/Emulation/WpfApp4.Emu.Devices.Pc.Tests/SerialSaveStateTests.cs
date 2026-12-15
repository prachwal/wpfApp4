using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.Pc;
using Xunit;

namespace WpfApp4.Emu.Devices.Pc.Tests;

public sealed class SerialSaveStateTests
{
    private const long Clock = 4_772_727;

    [Fact]
    public void Uart_RestoresInFlightFramesQueueAndInterruptLatch()
    {
        int originalIrqs = 0, restoredIrqs = 0;
        var original = new Uart8250(() => originalIrqs++, Clock) { WirePlug = true, FarSettings = new(9600) };
        var copy = new Uart8250(() => restoredIrqs++, Clock) { WirePlug = true, FarSettings = new(9600) };
        original.Out(3, 0x03);
        original.Out(1, 0x01);
        original.Out(4, 0x08);
        original.Out(0, 0x55);
        original.TrySendToComputer(0x33);
        original.TrySendToComputer(0x44);
        original.Advance(0);
        original.Advance(100);
        Uart8250State state = original.CaptureState();
        Assert.True(state.Transmitting);
        Assert.True(state.Receiving);
        Assert.Single(state.Incoming);
        copy.RestoreState(state);
        originalIrqs = restoredIrqs = 0;
        original.Advance(10_000); copy.Advance(10_000);
        Assert.Equal(original.In(5), copy.In(5));
        Assert.Equal(original.In(0), copy.In(0));
        Assert.Equal(originalIrqs, restoredIrqs);
        Assert.Equal(original.CaptureState().Incoming, copy.CaptureState().Incoming);
        Assert.Throws<InvalidDataException>(() => copy.RestoreState(state with { ClockHz = Clock + 1 }));
        Assert.Throws<InvalidDataException>(() => copy.RestoreState(state with { Incoming = new byte[257] }));
    }

    [Fact]
    public void Uart_SavesConnectedStateWithoutRepeatingBufferedHostOutput()
    {
        var uart = new Uart8250(() => { }, Clock) { FarSettings = new(9600) };
        List<byte> sent = [];
        Action<SerialByte> receiver = value => sent.Add(value.Value);
        uart.FarReceived += receiver;
        uart.SetDeviceLines(new(Cts: true, Dsr: false, Dcd: false, Ri: false));
        uart.Out(3, 0x03);
        uart.Out(0, 0x41);
        uart.Advance(0);
        uart.Out(0, 0x42);
        Uart8250State state = uart.CaptureState();
        Assert.True(state.Transmitting);
        Assert.True(state.ThrFull);
        Assert.Empty(sent);
        uart.Advance(10_000);
        uart.Advance(10_000);
        Assert.Equal([0x41, 0x42], sent.Select(static b => (int)b));
        sent.Clear();
        uart.RestoreState(state);
        uart.Advance(10_000);
        uart.Advance(10_000);
        Assert.Empty(sent);
        uart.Out(0, 0x43);
        uart.Advance(0);
        uart.Advance(10_000);
        Assert.Equal(0x43, Assert.Single(sent));
        uart.FarReceived -= receiver;
        uart.SetDeviceLines(null);
    }

    [Fact]
    public void Mouse_RestoresIdentificationDelayAndUnsentMotion()
    {
        var uart = new Uart8250(() => { }, Clock) { FarSettings = MicrosoftSerialMouse.Format };
        var copyUart = new Uart8250(() => { }, Clock) { FarSettings = MicrosoftSerialMouse.Format };
        var mouse = new MicrosoftSerialMouse(uart, Clock);
        var copy = new MicrosoftSerialMouse(copyUart, Clock);
        uart.Out(4, 3);
        mouse.Advance(100);
        mouse.Move(200, -3);
        mouse.SetButtons(true, false);
        copyUart.RestoreState(uart.CaptureState());
        copy.RestoreState(mouse.CaptureState());
        mouse.Advance(Clock / 10); copy.Advance(Clock / 10);
        mouse.Advance(Clock / 10); copy.Advance(Clock / 10);
        Assert.Equal(uart.CaptureState().Incoming, copyUart.CaptureState().Incoming);
        Assert.Equal(mouse.CaptureState(), copy.CaptureState());
        Assert.Throws<InvalidDataException>(() => copy.RestoreState(mouse.CaptureState() with { ClockHz = Clock + 1 }));
    }
}
