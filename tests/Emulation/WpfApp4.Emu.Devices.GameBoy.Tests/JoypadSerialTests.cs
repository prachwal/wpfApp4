using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Tests.Devices.GameBoy;

public sealed class JoypadSerialTests
{
    [Fact]
    public void Joypad_Uses_ActiveLow_Selected_Group_And_Requests_FallingEdgeInterrupt()
    {
        var interrupts = new GameBoyInterruptController();
        var joypad = new GameBoyJoypad(interrupts);
        joypad.Write(0x20);
        joypad.SetButtons(GameBoyButtons.Right | GameBoyButtons.A);
        Assert.Equal(0xEE, joypad.Read());
        Assert.Equal(16, interrupts.Requested & 16);
        joypad.Write(0x10);
        Assert.Equal(0xDE, joypad.Read());
    }

    [Fact]
    public void Serial_InternalClock_ShiftsEightHighBits_AndRequestsInterrupt()
    {
        var interrupts = new GameBoyInterruptController();
        var serial = new GameBoySerial(interrupts);
        serial.WriteData(0xA5);
        serial.WriteControl(0x81);
        for (var i = 0; i < 511; i++) serial.Tick();
        Assert.True(serial.TransferActive);
        serial.Tick();
        Assert.Equal(0x4B, serial.ReadData());
        for (var i = 0; i < 7 * 512; i++) serial.Tick();
        Assert.False(serial.TransferActive);
        Assert.Equal(0xFF, serial.ReadData());
        Assert.Equal(8, interrupts.Requested & 8);
    }
}
