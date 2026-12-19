using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Tests.Devices.GameBoy;

public sealed class TimerTests
{
    [Theory]
    [InlineData(0, 1024)]
    [InlineData(1, 16)]
    [InlineData(2, 64)]
    [InlineData(3, 256)]
    public void Timer_Increments_On_Selected_Divider_Falling_Edge(int select, int cycles)
    {
        var interrupts = new GameBoyInterruptController();
        interrupts.WriteEnable(4);
        var timer = new GameBoyTimer(interrupts);
        timer.Write(0xFF07, (byte)(4 | select));

        for (var i = 0; i < cycles - 1; i++) timer.Tick();
        Assert.Equal(0, timer.Read(0xFF05));
        timer.Tick();
        Assert.Equal(1, timer.Read(0xFF05));
    }

    [Fact]
    public void Overflow_Reloads_Tma_And_Requests_Interrupt_After_Four_Cycles()
    {
        var interrupts = new GameBoyInterruptController();
        interrupts.WriteEnable(4);
        var timer = new GameBoyTimer(interrupts);
        timer.Write(0xFF06, 0x42);
        timer.Write(0xFF05, 0xFF);
        timer.Write(0xFF07, 0x05);

        for (var i = 0; i < 16; i++) timer.Tick();
        Assert.Equal(0, timer.Read(0xFF05));
        Assert.False(interrupts.AnyPending);
        for (var i = 0; i < 3; i++) timer.Tick();
        Assert.False(interrupts.AnyPending);
        timer.Tick();
        Assert.Equal(0x42, timer.Read(0xFF05));
        Assert.Equal(4, interrupts.Pending);
    }

    [Fact]
    public void Writes_During_Reload_Use_The_Modulo()
    {
        var timer = new GameBoyTimer(new GameBoyInterruptController());
        timer.Write(0xFF06, 0x42);
        timer.Write(0xFF05, 0xFF);
        timer.Write(0xFF07, 0x05);
        for (int i = 0; i < 20; i++) timer.Tick();

        var restored = new GameBoyTimer(new GameBoyInterruptController());
        restored.RestoreState(timer.CaptureState());
        foreach (var device in new[] { timer, restored })
        {
            device.Write(0xFF05, 0x77);
            Assert.Equal(0x42, device.Read(0xFF05));
            device.Write(0xFF06, 0x63);
            Assert.Equal(0x63, device.Read(0xFF05));
            device.Tick();
            device.Write(0xFF05, 0x77);
            Assert.Equal(0x77, device.Read(0xFF05));
        }
    }

    [Fact]
    public void Writing_Tima_Before_Reload_Cancels_The_Interrupt()
    {
        var interrupts = new GameBoyInterruptController();
        interrupts.WriteEnable(4);
        var timer = new GameBoyTimer(interrupts);
        timer.Write(0xFF05, 0xFF);
        timer.Write(0xFF07, 0x05);
        for (int i = 0; i < 19; i++) timer.Tick();
        timer.Write(0xFF05, 0x77);
        timer.Tick();
        Assert.Equal(0x77, timer.Read(0xFF05));
        Assert.False(interrupts.AnyPending);
    }

    [Fact]
    public void Writing_Div_Can_Create_Timer_Falling_Edge()
    {
        var timer = new GameBoyTimer(new GameBoyInterruptController());
        timer.Write(0xFF07, 0x05);
        for (var i = 0; i < 8; i++) timer.Tick();
        timer.Write(0xFF04, 0);
        Assert.Equal(1, timer.Read(0xFF05));
    }
}
