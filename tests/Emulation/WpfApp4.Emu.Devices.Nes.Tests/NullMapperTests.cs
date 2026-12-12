using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

public sealed class NullMapperTests
{
    [Fact]
    public void Empty_Slot_Drives_Nothing_On_Either_Bus()
    {
        INesMapper mapper = new NullMapper();

        foreach (ushort address in new ushort[] { 0x4020, 0x6000, 0x8000, 0xFFFC, 0xFFFF })
        {
            Assert.False(mapper.CpuRead(address, out _));
            Assert.False(mapper.CpuPeek(address, out _));
        }

        mapper.CpuWrite(0x8000, 0x12); // goes nowhere
        Assert.Equal(0, mapper.PpuRead(0x0000));
        Assert.Equal(0, mapper.PpuRead(0x2000));
        mapper.PpuWrite(0x2000, 0x55); // no nametable RAM on an empty slot
        Assert.Equal(0, mapper.PpuRead(0x2000));
        Assert.Null(mapper.BatteryRam);
        Assert.False(mapper.IrqLine);
    }

    [Fact]
    public void Empty_Slot_State_Is_Empty_And_Restore_Checks_It()
    {
        var mapper = new NullMapper();

        Assert.Empty(mapper.CaptureState());
        mapper.RestoreState([]);
        Assert.Throws<ArgumentException>(() => mapper.RestoreState([1]));
    }
}
