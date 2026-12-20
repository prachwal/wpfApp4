using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.Machines.CoCo.Tests;

public sealed class CoCoPeripheralTests
{
    [Theory]
    [InlineData(CoCoBus.CoCoProfile, 0xFF49)]
    [InlineData(CoCoBus.Dragon32Profile, 0xFF41)]
    public void DiskControllerMapsRomAndTrackRegister(string profile, ushort trackRegister)
    {
        CoCoBus bus = new(profile);
        byte[] rom = new byte[8192];
        rom[0] = 0x42;
        bus.AttachDiskController(rom);
        Assert.Equal(0x42, bus.Read(0xC000));
        bus.Write(trackRegister, 7);
        Assert.Equal(7, bus.Read(trackRegister));
        bus.DetachDiskController();
        Assert.Equal(0xFF, bus.Read(0xC000));
    }

    [Fact]
    public void DragonPrinterCapturesRisingStrobe()
    {
        CoCoBus bus = new(CoCoBus.Dragon32Profile);
        List<byte> bytes = [];
        bus.PrinterByte = bytes.Add;
        bus.Write(0xFF02, 0xFF);
        bus.Write(0xFF03, 0x04);
        bus.Write(0xFF02, 0x41);
        bus.Write(0xFF20, 0x02);
        bus.Write(0xFF21, 0x04);
        bus.Write(0xFF20, 0x02);
        Assert.Equal(0x41, Assert.Single(bytes));
    }

    [Fact]
    public void SerialTransferResumesAtTheSavedBitInBothDirections()
    {
        CoCoBus bus = new();
        CoCoSerialPort port = Assert.IsType<CoCoSerialPort>(bus.Serial);
        SerialLineUart sender = new(CoCoBus.ClockHz);
        List<SerialByte> received = [];
        port.FarReceived += received.Add;
        Assert.True(sender.TrySend(0x53));
        Assert.True(port.TrySendToComputer(0x41));
        Assert.True(port.TrySendToComputer(0x42));
        for (int i = 0; i < 1500; i++)
        {
            sender.Advance(1, true);
            port.Advance(1, sender.Rxd);
        }

        CoCoBusSnapshot saved = bus.CaptureState();
        SerialLineUartState senderState = sender.CaptureState();
        List<bool> levels = [];
        for (int i = 0; i < 9000; i++)
        {
            sender.Advance(1, true);
            port.Advance(1, sender.Rxd);
            levels.Add(port.Rxd);
        }
        Assert.Equal(0x53, Assert.Single(received).Value);
        received.Clear();
        bus.RestoreState(saved);
        sender.RestoreState(senderState);
        for (int i = 0; i < levels.Count; i++)
        {
            sender.Advance(1, true);
            port.Advance(1, sender.Rxd);
            Assert.Equal(levels[i], port.Rxd);
        }
        Assert.Equal(0x53, Assert.Single(received).Value);
    }
}
