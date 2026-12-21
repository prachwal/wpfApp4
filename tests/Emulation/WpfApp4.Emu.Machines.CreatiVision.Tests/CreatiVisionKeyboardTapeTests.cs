using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Machines.CreatiVision;
using Xunit;

namespace WpfApp4.Emu.Machines.CreatiVision.Tests;

public sealed class CreatiVisionKeyboardTapeTests
{
    [Fact]
    public void SecondPlayerButtonTwoIsOnJoystickBankOnly()
    {
        CreatiVisionBus bus = new();
        bus.Write(0x1000, 0x0f);
        bus.Write(0x1001, 0x04);
        bus.Write(0x1003, 0x04);
        Assert.True(bus.SetPcKey(PcKey.Tab, PcKeyModifiers.None, true));
        bus.Write(0x1000, 0x0b);
        Assert.Equal(0, bus.Read(0x1002) & 0x80);
        bus.Write(0x1000, 0x07);
        Assert.Equal(0x80, bus.Read(0x1002) & 0x80);
        bus.ReleaseAllKeys();
        bus.Write(0x1000, 0x0b);
        Assert.Equal(0x80, bus.Read(0x1002) & 0x80);
    }

    [Fact]
    public void BiosAndPsgAreNotMappedIntoUnusedSpace()
    {
        byte[] bios = new byte[CreatiVisionBus.BiosSize];
        bios[0] = 0x42;
        CreatiVisionBus bus = new(bios);
        Assert.Equal(0x42, bus.Read(0xf800));
        Assert.Equal(0xff, bus.Read(0xc000));
        Assert.Equal(0xff, bus.Read(0xe000));
        Assert.Equal(0xff, bus.Read(0xf000));
        var before = bus.Psg.Capture().Registers[1];
        bus.Write(0xc000, 0x95);
        Assert.Equal(before, bus.Psg.Capture().Registers[1]);
    }

    [Fact]
    public void PsgReceivesLatchedPortBOnlyWhenCb2Pulses()
    {
        CreatiVisionBus bus = new();
        bus.Write(0x1002, 0xff);
        bus.Write(0x1003, 0x04);
        bus.Write(0x1002, 0x95);
        var saved = bus.CaptureState();
        Assert.NotEqual(5, bus.Psg.Capture().Registers[1]);

        CreatiVisionBus restored = new();
        restored.RestoreState(saved);
        restored.Write(0x1003, 0x2c); // CB2 pulse output.
        restored.Write(0x1002, 0x95);
        Assert.Equal(5, restored.Psg.Capture().Registers[1]);
        restored.Advance(1);
        Assert.True(restored.CaptureState().Pia!.Cb2);
    }

    [Fact]
    public void PiaReadsSelectedKeyboardBankAndReleasesKey()
    {
        CreatiVisionBus bus = new();
        bus.Write(0x1000, 0x0f);
        bus.Write(0x1001, 0x04);
        bus.Write(0x1002, 0x00);
        bus.Write(0x1003, 0x04);
        bus.Write(0x1000, 0x0d); // PA1 selects player 1 hand controller.
        Assert.Equal(0xff, bus.Read(0x1002));
        Assert.True(bus.SetPcKey(PcKey.F, PcKeyModifiers.None, true));
        Assert.Equal(0, bus.Read(0x1002) & 2);
        bus.Write(0x1000, 0x07); // PA3 selects player 2 hand controller.
        Assert.Equal(0xff, bus.Read(0x1002));
        bus.Write(0x1000, 0x0d);
        bus.ReleaseAllKeys();
        Assert.Equal(0xff, bus.Read(0x1002));
    }

    [Fact]
    public void RecorderFollowsMotorAndRestoresPosition()
    {
        CreatiVisionBus bus = new();
        bus.Write(0x1000, 0xc0);
        bus.Write(0x1001, 0x04);
        bus.TapeRecorder.Start();
        bus.Write(0x1000, 0x40);
        bus.Advance(1000);
        Assert.False(bus.TapeRecorder.HasSignal);
        bus.Write(0x1000, 0x00);
        bus.Advance(1000);
        var state = bus.CaptureState();
        bus.Write(0x1000, 0x80);
        bus.Advance(1000);
        bus.RestoreState(state);
        Assert.True(bus.TapeRecorder.IsRecording);
        Assert.Equal(1000, bus.TapeRecorder.Capture().Cycles);
    }
}
