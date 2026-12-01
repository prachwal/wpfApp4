using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Devices.Cia6526;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class C64UserPortPcTests
{
    [Fact]
    public void CycleAdapterReportsEveryCpuAccessAfterDataIsAvailable()
    {
        var cia = new C64Cia();
        var port = new C64CycleUserPortAdapter(cia);
        var pins = new List<byte>();
        port.PcPulsed += () => pins.Add(port.PortBPins);
        cia.Write(3, 0xFF);
        cia.Write(1, 0xA5);
        cia.Write(1, 0xA5);
        _ = cia.Read(1);
        _ = port.PortBPins;
        Assert.Equal(new byte[] { 0xA5, 0xA5, 0xA5 }, pins);
        port.Dispose();
        cia.Write(1, 0x5A);
        Assert.Equal(3, pins.Count);
    }

    [Fact]
    public void LegacyAdapterDoesNotPulseOnPinInspectionOrPeek()
    {
        var cia = new Cia6526();
        var port = new C64LegacyUserPortAdapter(cia);
        var pins = new List<byte>();
        port.PcPulsed += () => pins.Add(port.PortBPins);
        cia.Write(3, 0xFF);
        cia.Write(1, 0xA5);
        cia.Write(1, 0xA5);
        _ = cia.Read(1);
        _ = cia.Peek(1);
        _ = port.PortBPins;
        Assert.Equal(new byte[] { 0xA5, 0xA5, 0xA5 }, pins);
        port.Dispose();
        cia.Write(1, 0x5A);
        Assert.Equal(3, pins.Count);
    }
}
